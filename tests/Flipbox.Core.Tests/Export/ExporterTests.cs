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

    /// <summary>An encoder that writes part of a file and then fails, like a full disk.</summary>
    private static Action<Stream, AudioClip> FailingAfter(int goodFiles)
    {
        int written = 0;
        return (s, clip) =>
        {
            if (written++ < goodFiles)
            {
                WavWriter.Write24(s, clip);
                return;
            }
            s.Write(new byte[1000]);
            throw new IOException("There is not enough space on the disk.");
        };
    }

    private static AudioClip Loud(int n, float v) =>
        new(new[] { Enumerable.Repeat(v, n).ToArray(), Enumerable.Repeat(v, n).ToArray() }, 44100);

    private static Dictionary<string, byte[]> Snapshot(string dir) =>
        Directory.GetFiles(dir).ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes);

    private static void AssertNoTempLeft(string root) =>
        Assert.Empty(Directory.GetFileSystemEntries(root, "~flipbox-*", SearchOption.AllDirectories));

    /// <summary>Regression: a save that fails midway used to truncate the earlier file.</summary>
    [Fact] public void SaveLoop_FailingMidway_KeepsTheEarlierFile()
    {
        var root = NewRoot();
        try
        {
            var path = Exporter.SaveLoop(root, "s", "a.wav", Loud(500, 0.5f));
            var before = File.ReadAllBytes(path);

            Assert.Throws<IOException>(() => Exporter.SaveLoop(root, "s", "a.wav", Loud(900, 0.25f), FailingAfter(0)));

            Assert.Equal(before, File.ReadAllBytes(path));
            Assert.Equal(new[] { "a.wav" }, Directory.GetFiles(Path.Combine(root, "s")).Select(Path.GetFileName));
            AssertNoTempLeft(root);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact] public void SaveLoop_ReplacesTheFile_AndLeavesNoTemp()
    {
        var root = NewRoot();
        try
        {
            var path = Exporter.SaveLoop(root, "s", "a.wav", Loud(500, 0.5f));
            Exporter.SaveLoop(root, "s", "a.wav", Loud(900, 0.25f));
            Assert.Equal(900, AudioLoader.Load(path).Length);
            AssertNoTempLeft(root);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>A DAW may have the file open after it was dragged in, and then it can't be replaced.</summary>
    [Fact] public void SaveLoop_SameAudioAgain_ReusesTheFile_EvenWhileADawHasItOpen()
    {
        var root = NewRoot();
        try
        {
            var path = Exporter.SaveLoop(root, "s", "a.wav", Loud(500, 0.5f));
            var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, written);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Equal(path, Exporter.SaveLoop(root, "s", "a.wav", Loud(500, 0.5f)));
            Assert.Equal(written, File.GetLastWriteTimeUtc(path));

            Exporter.SaveLoop(root, "s", "a.wav", Loud(500, 0.4f)); // just as long, but another sound
            Assert.NotEqual(written, File.GetLastWriteTimeUtc(path));
            AssertNoTempLeft(root);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>Regression: the old chop set was deleted before the new one was written, so a failure midway
    /// lost both.</summary>
    [Fact] public void SaveChops_FailingMidway_KeepsTheEarlierSet()
    {
        var root = NewRoot();
        try
        {
            Exporter.SaveChops(root, "s", "f", Enumerable.Range(1, 5).Select(i => Loud(100 * i, 0.1f * i)).ToList());
            var dir = Path.Combine(root, "s", "f");
            var before = Snapshot(dir);

            Assert.Throws<IOException>(() => Exporter.SaveChops(root, "s", "f", Clips(3), FailingAfter(1)));

            var after = Snapshot(dir);
            Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
            foreach (var (name, bytes) in before) Assert.Equal(bytes, after[name]);
            Assert.Equal(new[] { "f" }, Directory.GetDirectories(Path.Combine(root, "s")).Select(Path.GetFileName));
            AssertNoTempLeft(root);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>Regression: the new files were moved in one by one, so a file that couldn't be replaced left the ones
    /// before it new and the rest old.</summary>
    [Fact] public void SaveChops_OneFileCannotBeReplaced_KeepsTheEarlierSet()
    {
        var root = NewRoot();
        try
        {
            Exporter.SaveChops(root, "s", "f", Enumerable.Range(1, 5).Select(i => Loud(100 * i, 0.1f * i)).ToList());
            var dir = Path.Combine(root, "s", "f");
            File.Delete(Path.Combine(dir, "03.wav"));
            Directory.CreateDirectory(Path.Combine(dir, "03.wav")); // in the way of the new 03.wav
            var before = Snapshot(dir);

            Assert.ThrowsAny<Exception>(() => Exporter.SaveChops(root, "s", "f", Clips(4)));

            var after = Snapshot(dir);
            Assert.Equal(before.Keys.OrderBy(k => k), after.Keys.OrderBy(k => k));
            foreach (var (name, bytes) in before) Assert.Equal(bytes, after[name]);
            AssertNoTempLeft(root);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact] public void SaveChops_AReadOnlyFile_KeepsTheEarlierSet_AndIsNamed()
    {
        var root = NewRoot();
        var locked = Path.Combine(root, "s", "f", "02.wav");
        try
        {
            Exporter.SaveChops(root, "s", "f", Enumerable.Range(1, 3).Select(i => Loud(100 * i, 0.1f * i)).ToList());
            File.SetAttributes(locked, FileAttributes.ReadOnly);
            var before = Snapshot(Path.Combine(root, "s", "f"));

            var e = Assert.ThrowsAny<Exception>(() => Exporter.SaveChops(root, "s", "f", Clips(3)));

            Assert.Contains("02.wav is read-only", e.Message);
            var after = Snapshot(Path.Combine(root, "s", "f"));
            foreach (var (name, bytes) in before) Assert.Equal(bytes, after[name]);
            AssertNoTempLeft(root);
        }
        finally
        {
            if (File.Exists(locked)) File.SetAttributes(locked, FileAttributes.Normal);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    /// <summary>If an earlier chop can't even be put back, it is kept where it is, and the message says where.</summary>
    [Fact] public void SaveChops_AChopCannotBePutBack_IsNotLost()
    {
        var root = NewRoot();
        try
        {
            Exporter.SaveChops(root, "s", "f", Enumerable.Range(1, 4).Select(i => Loud(100 * i, 0.1f * i)).ToList());
            var dir = Path.Combine(root, "s", "f");
            var before = Snapshot(dir);
            int second = 0, third = 0;
            void Move(string from, string to)
            {
                if (to == Path.Combine(dir, "03.wav") && ++third == 1) throw new IOException("No.");  // the new 03.wav in
                if (to == Path.Combine(dir, "02.wav") && ++second == 2) throw new IOException("No."); // the old 02.wav back
                File.Move(from, to);
            }

            var e = Assert.Throws<IOException>(() =>
                Exporter.SaveChops(root, "s", "f", Clips(4), WavWriter.Write24, Move));

            var kept = Assert.Single(Directory.GetDirectories(Path.Combine(root, "s"), "~flipbox-*"));
            Assert.Contains(kept, e.Message);
            Assert.Equal(new[] { "02.wav" }, Directory.GetFiles(kept).Select(Path.GetFileName));
            Assert.Equal(before["02.wav"], File.ReadAllBytes(Path.Combine(kept, "02.wav")));
            var after = Snapshot(dir);
            Assert.Equal(new[] { "01.wav", "03.wav", "04.wav" }, after.Keys.OrderBy(k => k));
            foreach (var (name, bytes) in after) Assert.Equal(before[name], bytes);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>As with a loop: chops dragged into a DAW may be open there, and then they can't be replaced.</summary>
    [Fact] public void SaveChops_SameChopsAgain_ReusesTheFiles_EvenWhileADawHasThemOpen()
    {
        var root = NewRoot();
        try
        {
            List<AudioClip> Set(float last) => new() { Loud(100, 0.5f), Loud(200, 0.25f), Loud(300, last) };
            var paths = Exporter.SaveChops(root, "s", "f", Set(0.125f));
            var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            foreach (var p in paths) File.SetLastWriteTimeUtc(p, written);

            using (new FileStream(paths[1], FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Equal(paths, Exporter.SaveChops(root, "s", "f", Set(0.125f)));
            Assert.All(paths, p => Assert.Equal(written, File.GetLastWriteTimeUtc(p)));

            Exporter.SaveChops(root, "s", "f", Set(0.75f)); // only the last one is another sound
            Assert.Equal(new[] { true, true, false }, paths.Select(p => File.GetLastWriteTimeUtc(p) == written));
            AssertNoTempLeft(root);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact] public void SaveChops_ReplacesTheSet_AndLeavesNoTemp()
    {
        var root = NewRoot();
        try
        {
            Exporter.SaveChops(root, "s", "f", Clips(5));
            var paths = Exporter.SaveChops(root, "s", "f", Enumerable.Range(1, 3).Select(i => Loud(10 * i, 0.5f)).ToList());
            Assert.Equal(new[] { 10, 20, 30 }, paths.Select(p => AudioLoader.Load(p).Length));
            Assert.Equal(new[] { "01.wav", "02.wav", "03.wav" },
                Directory.GetFiles(Path.Combine(root, "s", "f")).Select(Path.GetFileName).OrderBy(n => n));
            AssertNoTempLeft(root);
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
