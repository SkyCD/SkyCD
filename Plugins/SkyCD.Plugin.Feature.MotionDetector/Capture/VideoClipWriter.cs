using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using OpenCvSharp;
using SkyCD.Plugin.Feature.MotionDetector.Models;
using SkyCD.UI.Localization;

namespace SkyCD.Plugin.Feature.MotionDetector.Capture;

internal sealed class VideoClipWriter : IDisposable
{
    private readonly string target;
    private readonly AviClipWriter? avi;
    private readonly Process? encoder;
    private readonly Task<string>? errors;
    private bool completed;

    public VideoClipWriter(string directory, DateTimeOffset captured, CaptureOutputSettings settings, Size size,
        double fps, string? sourceId = null, string? sourceUrl = null,
        (double Latitude, double Longitude)? coordinates = null)
    {
        target = FrameWriter.CreateTargetPath(directory, captured, settings.Extension, sourceId);
        TemporaryPath = Path.ChangeExtension(target, ".tmp");
        var metadata = new CaptureFileMetadata(captured, sourceUrl, coordinates);
        if (settings.Format == CaptureOutputFormat.AVI)
        {
            avi = new AviClipWriter(TemporaryPath, size, fps, metadata);
            return;
        }
        var startInfo = new ProcessStartInfo("ffmpeg")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true
        };
        string[] arguments = ["-hide_banner", "-loglevel", "error", "-y", "-probesize", "32", "-analyzeduration", "0",
            "-f", "image2pipe", "-framerate",
            fps.ToString("R", CultureInfo.InvariantCulture), "-c:v", "bmp", "-i", "pipe:0", "-an",
            "-vf", $"scale={size.Width & ~1}:{size.Height & ~1}", "-c:v", "mpeg4",
            "-pix_fmt", "yuv420p", "-flush_packets", "1"];
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
        startInfo.ArgumentList.Add("-movflags");
        startInfo.ArgumentList.Add("use_metadata_tags");
        AddMetadata(startInfo, "creation_time", metadata.Timestamp);
        AddMetadata(startInfo, "software", CaptureFileMetadata.Software);
        if (metadata.Source is { } source)
        {
            AddMetadata(startInfo, "source", source);
        }
        if (metadata.Location is { } location)
        {
            AddMetadata(startInfo, "com.apple.quicktime.location.ISO6709", location);
        }
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("mp4");
        startInfo.ArgumentList.Add(TemporaryPath);

        using (File.Open(TemporaryPath, FileMode.CreateNew, FileAccess.Write))
        {
        }
        try
        {
            encoder = Process.Start(startInfo) ?? throw new IOException("Could not start FFmpeg.");
        }
        catch (Win32Exception exception)
        {
            File.Delete(TemporaryPath);
            throw new IOException(LocalizationService.Current.Get(MotionDetectorKeys.FfmpegMissing), exception);
        }
        catch
        {
            File.Delete(TemporaryPath);
            throw;
        }
        errors = encoder.StandardError.ReadToEndAsync();
    }

    public string TemporaryPath { get; }

    private static void AddMetadata(ProcessStartInfo encoder, string key, string value)
    {
        encoder.ArgumentList.Add("-metadata");
        encoder.ArgumentList.Add($"{key}={value}");
    }

    public void Write(Mat frame)
    {
        if (avi is not null)
        {
            avi.Write(frame);
            return;
        }
        Cv2.ImEncode(".bmp", frame, out var bytes);
        encoder!.StandardInput.BaseStream.Write(bytes);
    }

    public string Complete()
    {
        if (avi is not null)
        {
            avi.Complete();
        }
        else
        {
            encoder!.StandardInput.Close();
            if (!encoder.WaitForExit(5000))
            {
                throw new IOException("FFmpeg timed out finalizing the clip.");
            }
            if (encoder.ExitCode != 0)
            {
                throw new IOException(errors!.GetAwaiter().GetResult());
            }
        }

        File.Move(TemporaryPath, target);
        completed = true;
        return target;
    }

    public void Dispose()
    {
        try
        {
            avi?.Dispose();
            if (encoder is not null)
            {
                using (encoder)
                {
                    if (!encoder.HasExited)
                    {
                        encoder.Kill();
                        encoder.WaitForExit();
                    }
                }
            }
        }
        finally
        {
            if (!completed)
            {
                try { File.Delete(TemporaryPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
