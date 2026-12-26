namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>A TimeProvider the test moves by hand. Quota days and retention cutoffs turn on exact
/// instants, so no Format Predictor test reads the wall clock.</summary>
internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void SetUtcNow(DateTimeOffset now) => _now = now;

    public void Advance(TimeSpan by) => _now += by;
}
