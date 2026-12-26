using System.Threading;
using System.Threading.Tasks;
using JellyfinUpscalerPlugin.Models;

namespace JellyfinUpscalerPlugin.Services
{
    /// <summary>
    /// The part of UpscalerCore that a film needs, so tests can stand in for the AI service.
    /// </summary>
    public interface IUpscalerCore
    {
        Task<ImageUpscaleResult> UpscaleImageAsync(
            byte[] imageData,
            string model = "auto",
            int scale = 2,
            CancellationToken cancellationToken = default,
            bool unpacked = false);

        Task<int> ParallelFramesAsync(CancellationToken cancellationToken);
    }
}
