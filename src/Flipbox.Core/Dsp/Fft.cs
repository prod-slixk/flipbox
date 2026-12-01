using System.Collections.Concurrent;

namespace Flipbox.Core.Dsp;

public static class Fft
{
    /// <summary>Bit-reversal permutation and twiddle factors for one transform length (immutable, shared across threads).</summary>
    private sealed class Plan
    {
        public Plan(int n)
        {
            Rev = new int[n];
            int bits = System.Numerics.BitOperations.Log2((uint)n);
            for (int i = 0; i < n; i++)
            {
                int r = 0;
                for (int b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
                Rev[i] = r;
            }
            Cos = new double[Math.Max(1, n / 2)];
            Sin = new double[Math.Max(1, n / 2)];
            for (int k = 0; k < n / 2; k++)
            {
                Cos[k] = Math.Cos(-2 * Math.PI * k / n);
                Sin[k] = Math.Sin(-2 * Math.PI * k / n);
            }
        }

        public int[] Rev { get; }
        /// <summary>cos / sin of -2*pi*k/n, k &lt; n/2.</summary>
        public double[] Cos { get; }
        public double[] Sin { get; }
    }

    private static readonly ConcurrentDictionary<int, Plan> Plans = new();

    private static Plan PlanFor(int n) => Plans.GetOrAdd(n, static len => new Plan(len));

    /// <summary>In-place radix-2 forward FFT. Length must be a power of two. Thread-safe.</summary>
    public static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        if (im.Length != n) throw new ArgumentException("re and im must have the same length.");
        if (n == 0 || (n & (n - 1)) != 0) throw new ArgumentException("Length must be a power of two.");
        Transform(re.AsSpan(), im.AsSpan());
    }

    /// <summary>
    /// Forward FFT of the real signal in <paramref name="re"/> (length n, a power of two, at least 2), via one
    /// complex FFT of length n/2. On return <paramref name="re"/>/<paramref name="im"/>[0..n/2] hold bins 0..n/2
    /// (the rest is scratch). <paramref name="im"/>'s input is ignored. Thread-safe.
    /// </summary>
    public static void RealForward(float[] re, float[] im)
    {
        int n = re.Length;
        if (im.Length != n) throw new ArgumentException("re and im must have the same length.");
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("Length must be a power of two, at least 2.");
        int h = n / 2;

        // Pack z[k] = x[2k] + i x[2k+1] (ascending k never overwrites an unread x).
        for (int k = 0; k < h; k++) im[k] = re[2 * k + 1];
        for (int k = 0; k < h; k++) re[k] = re[2 * k];
        Transform(re.AsSpan(0, h), im.AsSpan(0, h));

        // Split: X[k] = Fe + W^k Fo and X[h-k] = conj(Fe - W^k Fo), with Fe = (Z[k] + conj Z[h-k]) / 2,
        // Fo = (Z[k] - conj Z[h-k]) / 2i, W = exp(-2 pi i / n).
        var plan = PlanFor(n);
        double z0r = re[0], z0i = im[0];
        re[0] = (float)(z0r + z0i); im[0] = 0;
        re[h] = (float)(z0r - z0i); im[h] = 0;
        for (int k = 1; k <= h / 2; k++)
        {
            double ar = re[k], ai = im[k], br = re[h - k], bi = im[h - k];
            double fer = (ar + br) / 2, fei = (ai - bi) / 2;
            double for_ = (ai + bi) / 2, foi = -(ar - br) / 2;
            double wr = plan.Cos[k], wi = plan.Sin[k];
            double tr = for_ * wr - foi * wi, ti = for_ * wi + foi * wr;
            re[k] = (float)(fer + tr); im[k] = (float)(fei + ti);
            re[h - k] = (float)(fer - tr); im[h - k] = (float)-(fei - ti);
        }
    }

    private static void Transform(Span<float> re, Span<float> im)
    {
        int n = re.Length;
        if (n < 2) return;
        var plan = PlanFor(n);

        var rev = plan.Rev;
        for (int i = 0; i < n; i++)
        {
            int j = rev[i];
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        double[] cos = plan.Cos, sin = plan.Sin;
        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len / 2, stride = n / len;
            for (int i = 0; i < n; i += len)
            {
                for (int k = 0; k < half; k++)
                {
                    double cr = cos[k * stride], ci = sin[k * stride];
                    int a = i + k, b = a + half;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = (float)(re[a] - tr); im[b] = (float)(im[a] - ti);
                    re[a] = (float)(re[a] + tr); im[a] = (float)(im[a] + ti);
                }
            }
        }
    }
}
