using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>A host environment with a chosen name. The options validator reads it to refuse fixture data
/// in Production, so tests that resolve Format Predictor options need one.</summary>
internal sealed class TestHostEnvironment(string name) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = name;
    public string ApplicationName { get; set; } = "PBA.Tests";
    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
