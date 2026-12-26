using Microsoft.Extensions.Options;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>An options monitor whose value the test sets directly, bypassing binding and validation.</summary>
internal sealed class TestOptionsMonitor<T>(T value) : IOptionsMonitor<T>
{
    public T CurrentValue { get; set; } = value;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}
