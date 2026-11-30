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
}
