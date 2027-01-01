namespace Flipbox.Core.Analysis;

public readonly record struct KeyResult(int Tonic, bool Minor, double Confidence, bool Clear)
{
    private static readonly string[] Names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    public string DisplayName => $"{Names[Tonic]} {(Minor ? "minor" : "major")}";
    public string ShortName => $"{Names[Tonic]}{(Minor ? "min" : "maj")}";

    public KeyResult Transposed(int semitones) => this with { Tonic = (((Tonic + semitones) % 12) + 12) % 12 };

    /// <summary>The smallest move, -6 to +5 semitones, that gives this key the notes of <paramref name="target"/>. A major
    /// key and its relative minor (C major and A minor) have the same notes, so no move is needed between them.</summary>
    public int SemitonesTo(KeyResult target) => (target.RelativeMinor - RelativeMinor + 18) % 12 - 6;

    private int RelativeMinor => Minor ? Tonic : (Tonic + 9) % 12;
}

/// <summary>Krumhansl-Kessler key finding by Pearson correlation against the 24 rotated profiles.</summary>
public static class KeyDetector
{
    private static readonly double[] MajorProfile = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
    private static readonly double[] MinorProfile = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };

    public static KeyResult Detect(double[] chroma)
    {
        if (chroma.Length != 12) throw new ArgumentException("Chroma must have 12 bins.", nameof(chroma));
        double mean = chroma.Average();
        double var = chroma.Sum(v => (v - mean) * (v - mean));
        if (!(var > 1e-12)) return new KeyResult(0, false, 0, false); // flat or silent: no key information

        double best = double.NegativeInfinity, second = double.NegativeInfinity;
        int bestTonic = 0; bool bestMinor = false;
        for (int minor = 0; minor < 2; minor++)
        {
            var profile = minor == 1 ? MinorProfile : MajorProfile;
            double pm = profile.Average(), pv = profile.Sum(v => (v - pm) * (v - pm));
            for (int tonic = 0; tonic < 12; tonic++)
            {
                double cov = 0;
                for (int pc = 0; pc < 12; pc++) cov += (chroma[pc] - mean) * (profile[(pc - tonic + 12) % 12] - pm);
                double r = cov / Math.Sqrt(var * pv);
                if (r > best) { second = best; best = r; bestTonic = tonic; bestMinor = minor == 1; }
                else if (r > second) second = r;
            }
        }
        double confidence = best - second;
        return new KeyResult(bestTonic, bestMinor, confidence, best >= 0.5 && confidence >= 0.05);
    }
}
