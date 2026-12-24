using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Runs the own-channel live check (plan slice 6, section 4.3) only when <see cref="KeyVariable"/> holds a key, set
/// from the DevSecrets vault for one test process (section 6.0). Without it the check shows as skipped, never as a
/// silent pass.
/// </summary>
public sealed class LiveOwnChannelFactAttribute : FactAttribute
{
    public const string KeyVariable = "FP_OWN_CHECK_KEY";

    public LiveOwnChannelFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(KeyVariable)))
        {
            Skip = $"Live own-channel check: set {KeyVariable} for this one test process to run it (plan slice 6, section 6.0).";
        }
    }
}
