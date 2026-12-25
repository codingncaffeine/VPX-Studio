using System.Buffers.Binary;
using VpxStudio.Core.Media;
using VpxStudio.Tests.Shared;

namespace VpxStudio.Core.Tests;

public sealed class VideoTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpxstudio-video-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("libavutil.so.61", "libswresample.so.7", "libavcodec.so.63", "libavformat.so.63", "libswscale.so.10")]
    [InlineData("avutil64-61.dll", "swresample64-7.dll", "avcodec64-63.dll", "avformat64-63.dll", "swscale64-10.dll")]
    [InlineData("libavutil.61.dylib", "libswresample.7.dylib", "libavcodec.63.dylib", "libavformat.63.dylib", "libswscale.10.dylib")]
    public void TheLibrariesAreFoundBesideVisualPinballWhateverTheirVersion(params string[] files)
    {
        var program = Path.Combine(_root, "VPinballX_BGFX");
        foreach (var file in files[1..])
        {
            File.WriteAllText(Path.Combine(_root, file), "");
        }

        Assert.Null(VideoProcess.FolderFor(program));
        File.WriteAllText(Path.Combine(_root, files[0]), "");
        Assert.Equal(_root, VideoProcess.FolderFor(program));
        Assert.Equal(files, VideoReader.Libraries.Select(name => Path.GetFileName(VideoReader.FileOf(_root, name))));
        Assert.Null(VideoProcess.FolderFor(null));
    }

    [Fact]
    public void WhatTheOtherProcessSendsIsShownUntilItIsStopped()
    {
        using var source = new VideoProcess(_root, "none", 640);
        var frames = new List<(int Width, int Height, byte[] Pixels)>();
        source.Frame += frame =>
        {
            frames.Add((frame.Width, frame.Height, frame.Pixels.ToArray()));
            if (frames.Count == 2)
            {
                source.Dispose();
            }
        };
        source.Listen(new MemoryStream([.. Picture(2, 1, 5), .. Picture(1, 2, 6), .. Picture(2, 1, 7)]));
        Assert.Equal([(2, 1), (1, 2)], frames.Select(frame => (frame.Width, frame.Height)));
        Assert.Equal([5, 5, 5, 5, 5, 5, 5, 5], frames[0].Pixels);

        // One that breaks off, and one that is no picture at all.
        using var other = new VideoProcess(_root, "none", 640);
        var count = 0;
        other.Frame += _ => count++;
        other.Listen(new MemoryStream([.. Picture(2, 1, 5), .. Picture(2, 1, 5)[..12]]));
        other.Listen(new MemoryStream(Picture(-1, 1, 5)));
        Assert.Equal(1, count);
        Assert.Null(VideoProcess.Main(["--version"]));

        static byte[] Picture(int width, int height, byte value)
        {
            var bytes = new byte[8 + (Math.Abs(width * height) * 4)];
            bytes.AsSpan(8).Fill(value);
            BinaryPrimitives.WriteInt32LittleEndian(bytes, width);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), height);
            return bytes;
        }
    }

    /// <summary>Plays a video with the libraries of a real Visual Pinball. Runs only when VPXSTUDIO_PROGRAM names one.</summary>
    [Fact]
    public void ARealVideoIsReadAndBeginsAgainAtItsEnd()
    {
        var folder = VideoProcess.FolderFor(Environment.GetEnvironmentVariable("VPXSTUDIO_PROGRAM"));
        Assert.SkipWhen(folder is null, "VPXSTUDIO_PROGRAM names no Visual Pinball with video libraries.");
        var file = Path.Combine(_root, "(Playfield) Sümple.mp4");
        File.WriteAllBytes(file, StandInVideo.Clip);
        using (var reader = new VideoReader(folder, file, 32))
        {
            Assert.Equal((32, 18, 100), (reader.Width, reader.Height, reader.Interval.TotalMilliseconds));

            // Ten pictures, five of each color, and round again.
            var greens = Enumerable.Range(0, 25).Select(_ => reader.Next()!).Select(pixels => pixels[(9 * 32 * 4) + 65] > pixels[(9 * 32 * 4) + 66]).ToList();
            Assert.Equal(Enumerable.Range(0, 25).Select(number => number % 10 < 5), greens);
        }

        using (var small = new VideoReader(folder, file, 1280))
        {
            Assert.Equal((64, 36), (small.Width, small.Height));
        }

        File.WriteAllText(file, "no video");
        Assert.Throws<InvalidOperationException>(() => new VideoReader(folder, file, 640));
    }
}
