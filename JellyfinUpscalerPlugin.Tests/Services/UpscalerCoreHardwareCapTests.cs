using System;
using FluentAssertions;
using JellyfinUpscalerPlugin.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>
    /// v1.8.3.14 — the auto decision must respect the hardware it runs on. Before this,
    /// a NAS with no GPU could be handed a full restoration net because the content
    /// heuristic only ever asked "what suits this material?".
    ///
    /// The cap is a correction, never a gate: an unreachable service (unknown tier)
    /// must reproduce the pre-1.8.3.14 pick exactly. Every test below therefore runs
    /// the same input twice — once capped, once uncapped — instead of asserting a
    /// hard-coded model name that a future heuristic tweak would break.
    /// </summary>
    [Collection(UpscalerCoreStaticCollection.Name)]
    public class UpscalerCoreHardwareCapTests : IDisposable
    {
        private readonly UpscalerCore _core;

        public UpscalerCoreHardwareCapTests()
        {
            var logger = new Mock<ILogger<UpscalerCore>>().Object;
            var httpUpscaler = new HttpUpscalerService(
                new Mock<ILogger<HttpUpscalerService>>().Object,
                new Mock<System.Net.Http.IHttpClientFactory>().Object);

            _core = new UpscalerCore(logger, httpUpscaler);
            UpscalerCore.UpdateHardwareTier(null);
        }

        // The tier lives in a static field (the resolver is synchronous and must not do
        // network I/O), so every test hands it back the way it found it.
        public void Dispose() => UpscalerCore.UpdateHardwareTier(null);

        private AutoPick LiveActionRealtimeSd() => _core.ResolveModelForVideoDetailed(
            genres: null, width: 640, height: 480, isBatch: false, forceAuto: true);

        private AutoPick LiveActionBatchHd() => _core.ResolveModelForVideoDetailed(
            genres: null, width: 1920, height: 1080, isBatch: true, forceAuto: true);

        [Fact]
        public void Unknown_tier_reproduces_the_pre_cap_pick_and_says_so()
        {
            var pick = LiveActionBatchHd();

            pick.SubstitutedFrom.Should().BeNull("no tier means no cap, so nothing is substituted for hardware reasons");
            pick.Signals.Should().Contain(s => s.StartsWith("Hardware: unknown"),
                "the UI has to be able to tell 'no cap' apart from 'cap allowed it'");
        }

        [Fact]
        public void Weak_cpu_never_returns_a_model_above_its_budget()
        {
            UpscalerCore.UpdateHardwareTier("weak-cpu");

            foreach (var pick in new[] { LiveActionRealtimeSd(), LiveActionBatchHd() })
            {
                HardwareBudget.WeightOf(pick.Model).Should().Be(HardwareBudget.Weight.Tiny,
                    $"a weak CPU cannot finish '{pick.Model}' in reasonable time");
            }
        }

        [Fact]
        public void Strong_cpu_never_returns_a_full_restoration_net()
        {
            UpscalerCore.UpdateHardwareTier("strong-cpu");

            HardwareBudget.WeightOf(LiveActionBatchHd().Model)
                .Should().Be(HardwareBudget.Weight.Light);
        }

        [Fact]
        public void A_capped_pick_explains_itself_instead_of_looking_like_a_wrong_choice()
        {
            var uncapped = LiveActionBatchHd().Model;
            UpscalerCore.UpdateHardwareTier("weak-cpu");
            var capped = LiveActionBatchHd();

            capped.Model.Should().NotBe(uncapped, "the uncapped pick is heavier than a weak CPU allows");
            capped.SubstitutedFrom.Should().Be(uncapped, "the UI shows what the heuristic actually wanted");
            capped.SubstitutionReason.Should().Contain("too heavy");
            capped.SubstitutionReason.Should().Contain("slow processor or older graphics",
                "a bare model id tells the user nothing about why their machine got something else");
            capped.Signals.Should().Contain(s => s.StartsWith("Hardware: slow processor"));
        }

        [Fact]
        public void A_gpu_gets_the_unrestricted_content_pick()
        {
            var uncapped = LiveActionBatchHd().Model;
            UpscalerCore.UpdateHardwareTier("strong-gpu");
            var onGpu = LiveActionBatchHd();

            onGpu.Model.Should().Be(uncapped, "a strong GPU affords everything, so the cap must be invisible");
            onGpu.SubstitutedFrom.Should().BeNull();
        }

        [Fact]
        public void An_unrecognised_tier_string_is_treated_as_unknown_not_as_zero_budget()
        {
            var uncapped = LiveActionBatchHd().Model;
            UpscalerCore.UpdateHardwareTier("quantum-tpu");   // a future service version

            LiveActionBatchHd().Model.Should().Be(uncapped,
                "an unparseable tier must degrade to old behaviour, never to the lightest model");
        }

        [Fact]
        public void UpdateHardwareTier_normalises_blank_input_back_to_unknown()
        {
            UpscalerCore.UpdateHardwareTier("weak-cpu");
            UpscalerCore.UpdateHardwareTier("   ");

            UpscalerCore.HardwareTier.Should().BeNull(
                "a service answering with an empty tier must clear the cap, not cap at whitespace");
        }

        [Fact]
        public void Auto_pick_reports_the_scale_the_model_will_really_apply()
        {
            // The service ignores the requested scale, so a pick that claims nothing
            // leaves the caller reporting the configured value - the original bug.
            var pick = LiveActionBatchHd();

            pick.Scale.Should().Be(ModelScale.NativeScaleOf(pick.Model),
                "the reported factor must be the model's own, not a wish");
            pick.Scale.Should().BeGreaterThan(0, "every curated catalog id encodes its scale");
        }

        [Fact]
        public void A_1080p_batch_job_no_longer_targets_8K()
        {
            // Before v1.8.3.14 this branch returned realesrgan-x4: 1920x1080 -> 7680x4320,
            // four times the compute of a 2x pass for an output no client can show.
            var pick = LiveActionBatchHd();

            pick.Scale.Should().Be(2, "1080x2 is 4K; 1080x4 is 8K and pointless");
        }

        [Fact]
        public void An_SD_batch_job_still_gets_the_full_4x_restore()
        {
            var pick = _core.ResolveModelForVideoDetailed(
                genres: null, width: 640, height: 480, isBatch: true, forceAuto: true);

            pick.Scale.Should().Be(4, "small sources are exactly where a 4x restore pays off");
        }

        // ------------------------------------------------------------------
        // Found by live-testing v1.8.3.14 on a CPU-only NAS (tier weak-cpu).
        // Every one of these passed the unit tests and still misbehaved in
        // production, so they are pinned here.
        // ------------------------------------------------------------------

        [Fact]
        public void Anime_batch_on_1080p_does_not_target_8K_either()
        {
            // The first cut only fixed the live-action branch; anime 1920x1080 still
            // resolved to a 4x model, i.e. 7680x4320.
            var pick = _core.ResolveModelForVideoDetailed(
                genres: new[] { "Animation" }, width: 1920, height: 1080,
                isBatch: true, forceAuto: true);

            pick.Scale.Should().BeLessThanOrEqualTo(2,
                "anime is not exempt from 4x-on-1080p being 8K");
        }

        [Fact]
        public void A_weak_cpu_gets_a_model_that_finishes_the_film()
        {
            // clearreality-x4 looks better but manages half a frame per second on four
            // cores: 46 hours for one 40 minute episode.
            UpscalerCore.UpdateHardwareTier("weak-cpu");

            foreach (var genres in new[] { null, new[] { "Animation" } })
            {
                var pick = _core.ResolveModelForVideoDetailed(
                    genres: genres, width: 640, height: 480, isBatch: true, forceAuto: true);

                pick.Model.Should().Be("fsrcnn-x2");
                pick.SubstitutionReason.Should().Contain("slow processor");
            }
        }

        [Fact]
        public void A_strong_cpu_gets_the_best_compact_model()
        {
            UpscalerCore.UpdateHardwareTier("strong-cpu");

            _core.ResolveModelForVideoDetailed(genres: null, width: 640, height: 480, isBatch: true, forceAuto: true)
                .Model.Should().Be("clearreality-x4");
            _core.ResolveModelForVideoDetailed(genres: new[] { "Animation" }, width: 640, height: 480, isBatch: true, forceAuto: true)
                .Model.Should().Be("anime-compact-x4");
        }

        [Theory]
        [InlineData(320, 240)]
        [InlineData(640, 480)]
        [InlineData(1920, 1080)]
        public void Integrated_graphics_get_a_compact_model(int width, int height)
        {
            UpscalerCore.UpdateHardwareTier("igpu");

            foreach (var genres in new[] { null, new[] { "Animation" } })
            {
                var pick = _core.ResolveModelForVideoDetailed(
                    genres: genres, width: width, height: height, isBatch: true, forceAuto: true);

                pick.Model.Should().BeOneOf("span-x4", "span-x2", "clearreality-x4", "realesrgan-animevideo-x4", "anime-compact-x4");
            }
        }

        [Theory]
        [InlineData("weak-cpu")]
        [InlineData("strong-cpu")]
        [InlineData("igpu")]
        public void A_4K_film_is_never_enlarged_because_the_hardware_is_weak(string tier)
        {
            // No 1x model is light. Enlarging to 8K with a lighter one is far more work still.
            UpscalerCore.UpdateHardwareTier(tier);

            var pick = _core.ResolveModelForVideoDetailed(
                genres: null, width: 3840, height: 2160, isBatch: true, forceAuto: true);

            pick.Scale.Should().Be(1);
        }

        [Fact]
        public void A_reason_never_names_a_model_that_was_substituted_away()
        {
            // Live finding: the reason read "-> Real-ESRGAN 4x." next to a fsrcnn-x2
            // pick. Reasons now describe the MATERIAL, so they stay true whatever the
            // budget filter does with them.
            UpscalerCore.UpdateHardwareTier("weak-cpu");

            foreach (var pick in new[] { LiveActionRealtimeSd(), LiveActionBatchHd() })
            {
                if (pick.SubstitutedFrom == null) continue;
                pick.Reason.Should().NotContain(pick.SubstitutedFrom,
                    $"the reason must not advertise '{pick.SubstitutedFrom}', which is not what runs");
            }
        }

        [Theory]
        [InlineData("weak-cpu")]
        [InlineData("strong-cpu")]
        [InlineData("igpu")]
        public void A_substitution_never_overshoots_the_target_size(string tier)
        {
            // Live finding after the ladder was added: the substitute was chosen by weight
            // alone, so a branch that deliberately picked a 2x model for 1080p was handed
            // the cheap-but-4x clearreality-x4 - 7680x4320, the very output the branch's
            // own reason text argued against.
            UpscalerCore.UpdateHardwareTier(tier);

            // v1.8.3.17: 4K is in the list now. It was left out before, and that omission
            // hid a live defect - a 4K source was enlarged to 8K because TargetScaleFor's
            // "1x" answer was computed but never acted on.
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3840, 2160) })
            {
                foreach (var genres in new[] { null, new[] { "Animation" } })
                {
                    var pick = _core.ResolveModelForVideoDetailed(
                        genres: genres, width: w, height: h, isBatch: true, forceAuto: true);

                    var target = ModelScale.TargetScaleFor(w, h);
                    var why = $"{tier} / {w}x{h} / anime={genres != null} resolved to {pick.Model}";

                    // The honest invariant: we never overshoot SILENTLY. Staying within the
                    // target needs no explanation; going past it must be a reported
                    // substitution carrying a reason the user can read.
                    if (pick.Scale > target)
                    {
                        pick.SubstitutedFrom.Should().NotBeNull(why);
                        pick.SubstitutionReason.Should().NotBeNullOrWhiteSpace(why);
                    }
                }
            }
        }

        [Fact]
        public void A_source_that_is_already_4K_is_cleaned_up_not_enlarged()
        {
            // No tier: nothing caps the pick, so this is the policy in its pure form.
            var pick = _core.ResolveModelForVideoDetailed(
                genres: null, width: 3840, height: 2160, isBatch: true, forceAuto: true);

            pick.Scale.Should().Be(1, "enlarging 4K produces something no client can display");
            pick.Reason.Should().Contain("already 4K");
        }

        [Fact]
        public void A_capped_SD_job_still_gets_a_real_4x_restore()
        {
            // The scale filter must not cost small sources their upscale: 4x is exactly
            // what an SD source needs, and clearreality-x4 delivers it within a Light budget.
            UpscalerCore.UpdateHardwareTier("strong-cpu");

            var pick = _core.ResolveModelForVideoDetailed(
                genres: null, width: 640, height: 480, isBatch: true, forceAuto: true);

            pick.Scale.Should().Be(4);
            HardwareBudget.WeightOf(pick.Model).Should().Be(HardwareBudget.Weight.Light);
        }

        [Fact]
        public void The_capped_fallback_is_always_a_model_the_service_can_actually_load()
        {
            UpscalerCore.UpdateHardwareTier("weak-cpu");

            foreach (var pick in new[] { LiveActionRealtimeSd(), LiveActionBatchHd() })
            {
                ModelAvailability.IsUsableUpscaler(pick.Model).Should().BeTrue(
                    $"'{pick.Model}' cannot be loaded: the cap must not route users into a dead end");
            }
        }
    }
}
