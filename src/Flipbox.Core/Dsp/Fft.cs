namespace Flipbox.Core.Dsp;

public static class Fft
{
    /// <summary>In-place radix-2 forward FFT. Length must be a power of two.</summary>
    public static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        if (im.Length != n) throw new ArgumentException("re and im must have the same length.");
        if (n == 0 || (n & (n - 1)) != 0) throw new ArgumentException("Length must be a power of two.");

        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            int half = len / 2;
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                    re[b] = (float)(re[a] - tr); im[b] = (float)(im[a] - ti);
                    re[a] = (float)(re[a] + tr); im[a] = (float)(im[a] + ti);
                    double ncr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = ncr;
                }
            }
        }
    }
}
