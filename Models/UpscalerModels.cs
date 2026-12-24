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
    /// Hardware profile information
    /// </summary>
    public class HardwareProfile
    {
        public string GpuVendor { get; set; } = "";
        public string GpuModel { get; set; } = "";
        public string GpuName { get; set; } = "";
        public string DriverVersion { get; set; } = "";
        public int VramMB { get; set; }
        public int CpuCores { get; set; }
        public int SystemRamMB { get; set; }
        public int TempDiskSpaceGB { get; set; }
        
        public bool SupportsCUDA { get; set; }
        public bool SupportsDirectML { get; set; }
        public bool OpenCVSupportsCUDA { get; set; }
        
        // Docker AI Service compatibility
        public bool ServiceAvailable { get; set; }
        public bool CudaAvailable { get; set; }
        public bool DirectMlAvailable { get; set; }
        public DateTime DetectionTime { get; set; } = DateTime.UtcNow;
        
        public List<string> AvailableProviders { get; set; } = new();
        public List<string> AvailableHwAccels { get; set; } = new();
        public string OpenCVInfo { get; set; } = "";
        
        public string RecommendedModel { get; set; } = "";
        public int RecommendedScale { get; set; } = 2;
        public int MaxConcurrentStreams { get; set; } = 1;

        /// <summary>
        /// Benchmark FPS from the AI service (0 = not yet benchmarked).
        /// Used to determine if real-time AI upscaling is feasible.
        /// </summary>
        public double BenchmarkFps { get; set; } = 0;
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

    // Data classes for benchmark results
    public class BenchmarkResults
    {
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
        public TimeSpan TotalDuration { get; set; }
        public SystemInfo SystemInfo { get; set; } = new();
        public HardwareProfile Hardware { get; set; } = new();
        public GPUInfo GPUInfo { get; set; } = new();
        public CPUInfo CPUInfo { get; set; } = new();
        public MemoryInfo MemoryInfo { get; set; } = new();
        public Dictionary<string, ModelPerformance> ModelPerformance { get; set; } = new();
        public Dictionary<string, ResolutionPerformance> ResolutionPerformance { get; set; } = new();
        public OptimalSettings OptimalSettings { get; set; } = new();
    }

    public class SystemInfo
    {
        public string OS { get; set; } = "";
        public string Architecture { get; set; } = "";
        public int ProcessorCount { get; set; }
        public string Platform { get; set; } = "";
        public bool IsContainer { get; set; }
        public bool IsNAS { get; set; }
        public bool IsARM { get; set; }
        public string iGPUType { get; set; } = "";
    }

    public class GPUInfo
    {
        public string Name { get; set; } = "";
        public string Vendor { get; set; } = "";
        public int VRAMSizeMB { get; set; }
    }

    public class CPUInfo
    {
        public string Name { get; set; } = "";
        public int Cores { get; set; }
        public string Architecture { get; set; } = "";
    }

    public class MemoryInfo
    {
        public int TotalMemoryMB { get; set; }
        public int AvailableMemoryMB { get; set; }
    }

    public class ModelPerformance
    {
        public string ModelName { get; set; } = "";
        public int ProcessingTimeMs { get; set; }
        public double AverageFPS { get; set; }
        public double QualityScore { get; set; }
        public double AverageCPUUsage { get; set; }
        public double AverageGPUUsage { get; set; }
        public bool IsRecommended { get; set; }
    }

    public class ResolutionPerformance
    {
        public string ResolutionName { get; set; } = "";
        public int SourceHeight { get; set; }
        public int TargetHeight { get; set; }
        public int ProcessingTimeMs { get; set; }
        public int MemoryUsageMB { get; set; }
        public double QualityImprovement { get; set; }
        public bool IsRecommended { get; set; }
    }

    public class OptimalSettings
    {
        public string RecommendedModel { get; set; } = "";

        /// <summary>
        /// v1.8.3.13 - one human-readable sentence explaining the hardware-based
        /// recommendation. The sidebar renders it under "Recommended Model"; before
        /// this the reasoning existed only inside CalculateOptimalSettings' branches.
        /// </summary>
        public string Reason { get; set; } = "";

        public string RecommendedMaxResolution { get; set; } = "";
        public string RecommendedQuality { get; set; } = "";
        public bool HardwareAcceleration { get; set; }
        public bool EnableAutoFallback { get; set; }
        public string FallbackModel { get; set; } = "";
        public int MaxConcurrentStreams { get; set; }
    }
}
