using Flipbox.Core.Analysis;

namespace Flipbox.Core.Tests.Analysis;

public class TempoEstimatorTests
{
    [Theory]
    [InlineData(72, 4)] [InlineData(95, 4)] [InlineData(140, 4)] [InlineData(150, 4)]
    [InlineData(72, 3)] [InlineData(95, 3)] [InlineData(140, 3)] [InlineData(150, 3)]
    public void Estimate_ClickTrack_Within005Bpm(double bpm, int bpb)
    {
        var env = OnsetEnvelope.Compute(TestSignals.ClickTrack(bpm, bpb, 0.37, 60).MixToMono(), 44100);
        Assert.InRange(TempoEstimator.Estimate(env, 0, env.Values.Length), bpm - 0.05, bpm + 0.05);
    }

    private static OnsetEnvelope Env(double bpm, int bpb, double secs) =>
        OnsetEnvelope.Compute(TestSignals.ClickTrack(bpm, bpb, 0.37, secs).MixToMono(), 44100);

    private static double WrapDiff(double a, double b, double period)
    {
        double d = (a - b) % period;
        if (d > period / 2) d -= period;
        if (d < -period / 2) d += period;
        return d;
    }

    [Fact]
    public void Refine_PhaseFrame_LandsOnAClick()
    {
        var env = Env(120, 4, 30);
        var r = TempoEstimator.Refine(env, 120, 2, 0.01, 0, env.Values.Length);
        double period = env.FramesPerSecond * 60 / r.Bpm;
        // Flux peaks ~6-12 ms (1-2 frames) before the click plus the 5 ms attack; GridAnalyzer.OnsetBiasSec corrects for it.
        Assert.InRange(Math.Abs(WrapDiff(r.PhaseFrame, env.SecToFrame(0.37), period)), 0, 3);
    }

    [Fact]
    public void GridScore_TruePhaseBeatsOffBeatPhase()
    {
        var env = Env(120, 4, 30);
        double period = env.FramesPerSecond * 60 / 120;
        double truePhase = env.SecToFrame(0.37) - 1;
        int n = env.Values.Length;
        Assert.True(TempoEstimator.GridScore(env, 120, truePhase, 0, n) >
                    2 * TempoEstimator.GridScore(env, 120, truePhase + period / 2, 0, n));
    }

    [Fact]
    public void GridScore_PhaseBeforeStart_EqualsAdvancedPhase()
    {
        var env = Env(120, 4, 30);
        double period = env.FramesPerSecond * 60 / 120;
        int start = 500, end = env.Values.Length;
        double phase = env.SecToFrame(0.37) - 1;
        double advanced = phase + Math.Ceiling((start - phase) / period) * period;
        double early = TempoEstimator.GridScore(env, 120, phase, start, end);
        Assert.Equal(TempoEstimator.GridScore(env, 120, advanced, start, end), early, 9);
        Assert.Equal(early, TempoEstimator.GridScore(env, 120, phase - 3 * period, start, end), 9);
        Assert.True(early > 0);
    }

    [Fact]
    public void Refine_SubWindow_FindsSameBpm()
    {
        var env = Env(140, 4, 30);
        int a = (int)env.FramesPerSecond * 8, b = (int)env.FramesPerSecond * 24;
        var r = TempoEstimator.Refine(env, 140, 2, 0.01, a, b);
        Assert.InRange(r.Bpm, 139.95, 140.05);
        Assert.InRange(r.PhaseFrame, a, a + env.FramesPerSecond * 60 / 140 + 1e-9);
        Assert.InRange(TempoEstimator.Estimate(env, a, b), 139.95, 140.05);
    }

    [Fact]
    public void Estimate_StrongDownbeats_ReturnsBeatRate()
    {
        var env = Env(109.5, 3, 40);
        var cands = TempoEstimator.Coarse(env, 0, env.Values.Length);
        var rawBest = cands.MaxBy(c => c.Score);
        var wBest = cands.MaxBy(c => c.WeightedScore);
        // Raw autocorrelation prefers the slow octave here (~54.7 BPM); only the prior-weighted winner is true.

        Assert.True(rawBest.Bpm < 80);
        Assert.InRange(wBest.Bpm, 109.5 - 3, 109.5 + 3);
        Assert.InRange(TempoEstimator.Estimate(env, 0, env.Values.Length), 109.45, 109.55);

    }
}
