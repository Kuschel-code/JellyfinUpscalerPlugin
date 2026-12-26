using System.Linq;
using System.Reflection;
using FluentAssertions;
using JellyfinUpscalerPlugin.Controllers;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace JellyfinUpscalerPlugin.Tests.Services
{
    /// <summary>
    /// Endpoints only the admin dashboard calls. They carried just the controller-wide
    /// [Authorize], so any signed-in user could list every library with its server paths,
    /// read the queue, queue GPU work, and cancel or reprioritise other people's jobs,
    /// while pause and resume next to them were already admin-only.
    /// </summary>
    public class AdminOnlyEndpointTests
    {
        [Theory]
        [InlineData(nameof(UpscalerController.GetLibraries))]
        [InlineData(nameof(UpscalerController.GetQueueStatus))]
        [InlineData(nameof(UpscalerController.EnqueueJob))]
        [InlineData(nameof(UpscalerController.CancelQueuedJob))]
        [InlineData(nameof(UpscalerController.SetJobPriority))]
        [InlineData(nameof(UpscalerController.PauseQueue))]
        [InlineData(nameof(UpscalerController.ResumeQueue))]
        [InlineData(nameof(UpscalerController.GetPreUpscaledVideos))]
        // These start hours of GPU work, write next to the media, control other people's jobs or
        // return a full frame of any item, whether or not the caller may see its library.
        [InlineData(nameof(UpscalerController.ProcessVideo))]
        [InlineData(nameof(UpscalerController.ProcessItem))]
        [InlineData(nameof(UpscalerController.UpscaleItemImages))]
        [InlineData(nameof(UpscalerController.GetComparisonData))]
        [InlineData(nameof(UpscalerController.PreviewClip))]
        [InlineData(nameof(UpscalerController.Doctor))] // names device files and folders of the server
        [InlineData(nameof(UpscalerController.GetActiveJobs))]
        [InlineData(nameof(UpscalerController.PauseJob))]
        [InlineData(nameof(UpscalerController.ResumeJob))]
        [InlineData(nameof(UpscalerController.CancelJob))]
        [InlineData(nameof(UpscalerController.FaceRestoreFrame))]
        [InlineData(nameof(UpscalerController.FaceRestoreLoad))]
        [InlineData(nameof(UpscalerController.FaceRestoreUnload))]
        [InlineData(nameof(UpscalerController.FilterPreview))]
        [InlineData(nameof(UpscalerController.GetFilterPreviewFrame))]
        public void Requires_an_administrator(string action)
        {
            var method = typeof(UpscalerController).GetMethods().Single(m => m.Name == action);
            method.GetCustomAttributes<AuthorizeAttribute>().Should().Contain(a => a.Policy == "RequiresElevation",
                $"{action} is called only by the admin dashboard");
        }
    }
}
