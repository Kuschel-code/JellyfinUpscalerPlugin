using System;
using System.Collections.Generic;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// v1.8.3.14 — the missing link between the two recommendation systems this plugin
    /// already had: content-based model selection (<see cref="UpscalerCore"/>, "what suits
    /// this material?") and the hardware-aware recommender in the Python service
    /// (<c>/recommend</c>, "what can this machine do?"). They were deliberately separate
    /// and never spoke to each other, so auto-mode could pick a heavy restoration model
    /// on a Celeron that the hardware advisor would have refused outright.
    ///
    /// This class does NOT add a third recommender. It classifies models into four coarse
    /// weight bands and answers one question: <i>may this hardware tier run that band?</i>
    /// The existing candidate chain in <c>UpscalerCore.Pick</c> then simply skips candidates
    /// that fail the check, and the existing v1.8.3.7 substitution reporting explains why.
    /// </summary>
    internal static class HardwareBudget
    {
        /// <summary>Coarse cost band of a model. Precision is not the point — order of magnitude is.</summary>
        public enum Weight
        {
            /// <summary>FSRCNN and ESPCN: 3.5 frames of 640x360 per second on four cores. Runs on anything.</summary>
            Tiny,
            /// <summary>SPAN and the compact nets: half a frame per second on the same four cores.</summary>
            Light,
            /// <summary>Everything between; also what we know nothing about.</summary>
            Medium,
            /// <summary>RealPLKSR, full ESRGAN, DAT, SwinIR. For a graphics card of its own.</summary>
            Heavy,
        }

        /// <summary>
        /// Hardware tiers as reported by the service's <c>/recommend</c> endpoint
        /// (docker-ai-service/app/main.py: strong-gpu | mid-gpu | igpu | strong-cpu | weak-cpu).
        /// Unknown or missing input means "no cap" — auto must never block on this.
        /// </summary>
        public static Weight? MaxWeightFor(string? tier)
        {
            if (string.IsNullOrWhiteSpace(tier)) return null;
            switch (tier.Trim().ToLowerInvariant())
            {
                case "strong-gpu":
                case "mid-gpu":
                    return Weight.Heavy;
                case "igpu":
                    return Weight.Medium;
                case "strong-cpu":
                    return Weight.Light;
                case "weak-cpu":
                    return Weight.Tiny;
                default:
                    return null;   // unknown tier string -> behave exactly as before
            }
        }

        // Explicitly classified models. Everything not listed falls back to the prefix rules
        // below, so a newly added catalog entry degrades to a sensible guess instead of
        // silently being treated as free.
        private static readonly Dictionary<string, Weight> Explicit = new(StringComparer.OrdinalIgnoreCase)
        {
            // Tiny
            ["fsrcnn-x2"] = Weight.Tiny,
            ["fsrcnn-x3"] = Weight.Tiny,
            ["fsrcnn-x4"] = Weight.Tiny,
            ["espcn-x2"] = Weight.Tiny,
            ["espcn-x3"] = Weight.Tiny,
            ["espcn-x4"] = Weight.Tiny,

            // Light
            ["lapsrn-x2"] = Weight.Light,
            ["lapsrn-x4"] = Weight.Light,
            ["lapsrn-x8"] = Weight.Light,
            ["nomosuni-compact-x2"] = Weight.Light,
            ["anime-compact-x4"] = Weight.Light,
            // clearreality-x4 measured 32x faster than realesrgan-x4 per CPU tile (v1.8.3.4 eval)
            ["clearreality-x4"] = Weight.Light,
            ["fallin-soft-x2"] = Weight.Light,

            ["span-x2"] = Weight.Light,
            ["span-x4"] = Weight.Light,
            ["lsdir-compact-x4"] = Weight.Light,

            // Medium
            ["edsr-x2"] = Weight.Medium,
            ["edsr-x3"] = Weight.Medium,
            ["edsr-x4"] = Weight.Medium,
            ["realesrgan-animevideo-x4"] = Weight.Medium,
            // 1x restoration: no enlargement, but a full RealPLKSR net per frame.
            ["dejpg-realplksr-1x"] = Weight.Medium,
            ["denoise-realplksr-1x"] = Weight.Medium,

            // Heavy — full restoration nets
            ["realesrgan-x4"] = Weight.Heavy,
            ["realesrgan-x4-256"] = Weight.Heavy,
            ["nomos2-realplksr-x4"] = Weight.Heavy,
            ["purephoto-realplksr-x4"] = Weight.Heavy,
            ["apisr-anime-x2"] = Weight.Heavy,
            ["realesrgan-x2-plus"] = Weight.Heavy,
            ["ultrasharp-v2-x4"] = Weight.Heavy,
            ["nomos2-dat2-x4"] = Weight.Heavy,
            ["nomos8kdat-x4"] = Weight.Heavy,
            ["swinir-x4"] = Weight.Heavy,
            ["swinir-small-x2"] = Weight.Medium,
            ["swinir-small-x4"] = Weight.Medium,
            ["fsdedither-x4"] = Weight.Heavy,
        };

        /// <summary>
        /// Weight of a model id. Unlisted ids are classified by architecture prefix so the
        /// catalog can grow without this table being the bottleneck; imported community
        /// models (<c>omdb-*</c>) are treated as Medium because their size is unknown.
        /// </summary>
        public static Weight WeightOf(string? modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId)) return Weight.Medium;
            if (Explicit.TryGetValue(modelId, out var w)) return w;

            var id = modelId.ToLowerInvariant();
            if (id.StartsWith("fsrcnn", StringComparison.Ordinal) ||
                id.StartsWith("espcn", StringComparison.Ordinal))
                return Weight.Tiny;

            if (id.StartsWith("lapsrn", StringComparison.Ordinal) ||
                id.Contains("compact", StringComparison.Ordinal))
                return Weight.Light;

            if (id.Contains("dat", StringComparison.Ordinal) ||
                id.Contains("swinir", StringComparison.Ordinal) ||
                id.Contains("hat", StringComparison.Ordinal))
                return Weight.Heavy;

            return Weight.Medium;
        }

        /// <summary>
        /// True when <paramref name="modelId"/> is within budget for <paramref name="tier"/>.
        /// An unknown tier (service unreachable, new tier string) always returns true — the
        /// cap is an improvement, never a gate.
        /// </summary>
        public static bool FitsTier(string? modelId, string? tier)
        {
            var max = MaxWeightFor(tier);
            if (max == null) return true;
            return WeightOf(modelId) <= max.Value;
        }

        /// <summary>
        /// Stand-ins that fit <paramref name="max"/>, best picture first. A branch's own
        /// fallbacks do not know the order within a weight class.
        /// </summary>
        public static string[] AffordableLadder(Weight max, bool isAnime) => (max, isAnime) switch
        {
            (Weight.Tiny, _) => new[] { "fsrcnn-x2" },
            (Weight.Light, true) => new[] { "anime-compact-x4", "span-x2", "nomosuni-compact-x2", "fsrcnn-x2" },
            (_, true) => new[] { "realesrgan-animevideo-x4", "anime-compact-x4", "span-x2", "fsrcnn-x2" },
            _ => new[] { "clearreality-x4", "span-x4", "span-x2", "nomosuni-compact-x2", "fsrcnn-x2" },
        };

        /// <summary>Human-readable tier label for signals and substitution reasons.</summary>
        public static string DescribeTier(string? tier) => (tier ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "strong-gpu" => "strong GPU",
            "mid-gpu" => "GPU",
            "igpu" => "integrated GPU",
            "strong-cpu" => "multi-core processor",
            "weak-cpu" => "slow processor or older graphics",
            _ => "unknown hardware",
        };
    }
}
