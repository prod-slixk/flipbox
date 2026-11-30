using Flipbox.Core.Audio;
using Flipbox.Core.Export;

namespace Flipbox.Core.Tests.Export;

public class ExporterTests
{
    private static AudioClip Clip() => new(new[] { new float[100], new float[100] }, 44100);

    private static string NewRoot() => Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());

    private static List<AudioClip> Clips(int n) => Enumerable.Range(0, n).Select(_ => Clip()).ToList();

    [Fact] public void SaveLoop_WritesUnderSongFolder()
    {
        var root = NewRoot();
        try
        {
            var path = Exporter.SaveLoop(root, "What? Song", "a.wav", Clip());
            Assert.True(File.Exists(path));
            Assert.Equal("What_ Song", Path.GetFileName(Path.GetDirectoryName(path)));
            Assert.Equal(Path.Combine(root, "What_ Song", "a.wav"), path);
            Exporter.SaveLoop(root, "What? Song", "a.wav", Clip()); // overwrite does not throw
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact] public void SaveChops_NumbersFilesInOrder()
    {
        var root = NewRoot();
        try
        {
            var paths = Exporter.SaveChops(root, "s", "s - sparse chops (beat)", Clips(3));
            Assert.Equal(new[] { "01.wav", "02.wav", "03.wav" }, paths.Select(Path.GetFileName));
            Assert.All(paths, p => Assert.True(File.Exists(p)));
            Assert.Equal(Path.Combine(root, "s", "s - sparse chops (beat)"), Path.GetDirectoryName(paths[0]));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact] public void SaveChops_ReExportRemovesStaleNumberedFilesOnly()
    {
        var root = NewRoot();
        try
        {
            Exporter.SaveChops(root, "s", "f", Clips(5));
            var dir = Path.Combine(root, "s", "f");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "keep");
            File.WriteAllText(Path.Combine(dir, "my.wav"), "keep");
            var paths = Exporter.SaveChops(root, "s", "f", Clips(2));
            Assert.Equal(2, paths.Count);
            Assert.False(File.Exists(Path.Combine(dir, "03.wav")));
            Assert.False(File.Exists(Path.Combine(dir, "05.wav")));
            Assert.True(File.Exists(Path.Combine(dir, "notes.txt")));
            Assert.True(File.Exists(Path.Combine(dir, "my.wav")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
