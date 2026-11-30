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

    [Theory] [InlineData("")] [InlineData("..")]
    public void SaveLoop_EmptyOrDotSongGoesToUntitledInsideRoot(string song)
    {
        var root = NewRoot();
        try
        {
            var path = Exporter.SaveLoop(root, song, "a.wav", Clip());
            Assert.Equal(Path.Combine(root, "untitled", "a.wav"), path);
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(Path.Combine(root, "a.wav")));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact] public void SaveChops_BadFolderNameThrowsAndDeletesNothing()
    {
        var root = NewRoot();
        var other = NewRoot();
        try
        {
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(other);
            var rootFile = Path.Combine(root, "01.wav");
            var otherFile = Path.Combine(other, "01.wav");
            File.WriteAllText(rootFile, "keep");
            File.WriteAllText(otherFile, "keep");
            foreach (var bad in new[] { "..", ".", "", other, "a/b", "..\\x" })
                Assert.Throws<ArgumentException>(() => Exporter.SaveChops(root, "s", bad, Clips(1)));
            Assert.True(File.Exists(rootFile));
            Assert.True(File.Exists(otherFile));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (Directory.Exists(other)) Directory.Delete(other, true);
        }
    }

    [Fact] public void SaveLoop_BadFileNameThrows()
    {
        var root = NewRoot();
        try
        {
            foreach (var bad in new[] { "..", "", Path.Combine(Path.GetTempPath(), "evil.wav"), "..\\evil.wav", "a/b.wav" })
                Assert.Throws<ArgumentException>(() => Exporter.SaveLoop(root, "s", bad, Clip()));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact] public void SaveChops_DeletionStaysWithinTheChopFolder()
    {
        var root = NewRoot();
        try
        {
            Exporter.SaveChops(root, "s", "sibling", Clips(3));
            Exporter.SaveChops(root, "s", "f", Clips(3));
            var dir = Path.Combine(root, "s", "f");
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            File.WriteAllText(Path.Combine(dir, "sub", "01.wav"), "keep");
            File.WriteAllText(Path.Combine(dir, "1.wav"), "keep");
            File.WriteAllText(Path.Combine(dir, "١٢.wav"), "keep"); // Arabic-Indic digits
            Exporter.SaveChops(root, "s", "f", Clips(1));
            Assert.True(File.Exists(Path.Combine(dir, "sub", "01.wav")));
            Assert.True(File.Exists(Path.Combine(dir, "1.wav")));
            Assert.True(File.Exists(Path.Combine(dir, "١٢.wav")));
            Assert.False(File.Exists(Path.Combine(dir, "02.wav")));
            foreach (var n in new[] { "01.wav", "02.wav", "03.wav" })
                Assert.True(File.Exists(Path.Combine(root, "s", "sibling", n)));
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
