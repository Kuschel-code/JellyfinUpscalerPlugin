using System;
using System.Collections.Generic;

namespace JellyfinUpscalerPlugin.Models
{
    /// <summary>
    /// Video processing request model
    /// </summary>
    public class VideoProcessRequest
    {
        public string InputPath { get; set; } = "";
        public string OutputPath { get; set; } = "";
        public string? Model { get; set; }
        public int? Scale { get; set; }
        public string? Quality { get; set; }
    }

    /// <summary>How a film is to be upscaled. Queued jobs keep these on disk across a restart.</summary>
    public class VideoProcessingOptions
    {
        /// <summary>Empty or "auto" picks one for the film.</summary>
        public string Model { get; set; } = "auto";
        /// <summary>Only for models that do not name their own scale.</summary>
        public int ScaleFactor { get; set; } = 2;
        public string QualityLevel { get; set; } = "medium";
        /// <summary>For the automatic choice: drawings need another model than live action.</summary>
        public string[] Genres { get; set; } = Array.Empty<string>();

        public VideoProcessingOptions() { }

        public VideoProcessingOptions(VideoProcessingOptions other)
        {
            Model = other.Model;
            ScaleFactor = other.ScaleFactor;
            QualityLevel = other.QualityLevel;
            Genres = other.Genres;
        }
    }

    /// <summary>What the pipeline has to know about a film, as ffmpeg decodes it.</summary>
    public class VideoInfo
    {
        public int Width { get; set; }
        public int Height { get; set; }
        /// <summary>0 when the file does not say.</summary>
        public double FrameRate { get; set; }
        public TimeSpan Duration { get; set; }
        public bool IsInterlaced { get; set; }
        /// <summary>Pixel shape as "N/D" when pixels are not square (DVD, anamorphic), else null.</summary>
        public string? SampleAspectRatio { get; set; }
        /// <summary>ffprobe codec names in stream order.</summary>
        public string[] AudioCodecs { get; set; } = Array.Empty<string>();
        public string[] SubtitleCodecs { get; set; } = Array.Empty<string>();
        public int BitDepth { get; set; } = 8;
        public string ColorSpace { get; set; } = "";
        public string ColorTransfer { get; set; } = "";
        public string ColorPrimaries { get; set; } = "";
        public bool IsHDR { get; set; }
        public bool HasDynamicHDR { get; set; }
        public string? MasteringDisplayMetadata { get; set; }
        public string? ContentLightMetadata { get; set; }
    }

    /// <summary>
    /// Processing job information
    /// </summary>
    public class ProcessingJob
    {
        public string Id { get; set; } = "";
        public string InputPath { get; set; } = "";
        public string OutputPath { get; set; } = "";
        public VideoProcessingOptions Options { get; set; } = new();
        public VideoProcessingOptions OptimizedOptions { get; set; } = new();
        public VideoInfo InputInfo { get; set; } = new();
        public ProcessingStatus Status { get; set; }
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
        /// <summary>What the job is doing, for the dashboard.</summary>
        public string Phase { get; set; } = "";

        public TimeSpan ProcessingDuration => EndTime > StartTime ? EndTime - StartTime : DateTime.UtcNow - StartTime;
    }

    /// <summary>
    /// Video processing result
    /// </summary>
    public class VideoProcessingResult
    {
        public bool Success { get; set; }
        public string OutputPath { get; set; } = "";
        public TimeSpan ProcessingTime { get; set; }
        public string Error { get; set; } = "";
    }

    /// <summary>
    /// Processing status enumeration
    /// </summary>
    public enum ProcessingStatus
    {
        Starting,
        Processing,
        Completed,
        Failed,
        Cancelled
    }
}
