using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Text.Json;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// A bad Format Predictor setting must stop the app: it may never silently keep YouTube data past
// policy, or let a margin wipe history. Each failing case changes one value from valid defaults.
public class OptionsValidationTests
{
    private static ValidateOptionsResult Validate(
        FormatPredictorOptions options, string environment = "Development",
        Func<string, TimeZoneInfo>? resolver = null, string? youTubeApiKey = null) =>
        new FormatPredictorOptionsValidator(new TestHostEnvironment(environment),
                resolver ?? TimeZoneInfo.FindSystemTimeZoneById, () => youTubeApiKey)
            .Validate(Options.DefaultName, options);

    private static FormatPredictorOptions WithRetention(FormatPredictorRetentionOptions retention) =>
        new() { Retention = retention };

    [Fact]
    public void Validate_Defaults_Succeed()
    {
        Assert.True(Validate(new FormatPredictorOptions()).Succeeded);
        Assert.True(Validate(new FormatPredictorOptions(), "Production").Succeeded);
    }

    [Theory]
    [InlineData(nameof(FormatPredictorRetentionOptions.UnapprovedDays))]
    [InlineData(nameof(FormatPredictorRetentionOptions.MetadataDays))]
    [InlineData(nameof(FormatPredictorRetentionOptions.TextDays))]
    [InlineData(nameof(FormatPredictorRetentionOptions.ConfirmationDays))]
    public void Validate_LimitPlusMarginOver30_Fails(string setting)
    {
        var retention = setting switch
        {
            nameof(FormatPredictorRetentionOptions.UnapprovedDays) => new FormatPredictorRetentionOptions { UnapprovedDays = 31 },
            nameof(FormatPredictorRetentionOptions.MetadataDays) => new FormatPredictorRetentionOptions { MetadataDays = 31 },
            nameof(FormatPredictorRetentionOptions.TextDays) => new FormatPredictorRetentionOptions { TextDays = 31 },
            _ => new FormatPredictorRetentionOptions { ConfirmationDays = 31 },
        };

        var result = Validate(WithRetention(retention));

        Assert.True(result.Failed);
        Assert.Contains($"FormatPredictor:Retention:{setting}", result.FailureMessage);
    }

    [Fact]
    public void Validate_ApprovedMonthsOver36_Fails()
    {
        Assert.True(Validate(WithRetention(new FormatPredictorRetentionOptions { ApprovedMonths = 37 })).Failed);
        Assert.True(Validate(WithRetention(new FormatPredictorRetentionOptions { ApprovedMonths = 0 })).Failed);
        Assert.True(Validate(WithRetention(new FormatPredictorRetentionOptions { ApprovedMonths = 36 })).Succeeded);
    }

    [Fact]
    public void Validate_MarginUnder1Day_Fails()
    {
        Assert.True(Validate(WithRetention(new FormatPredictorRetentionOptions { SafetyMarginDays = 0 })).Failed);
        // A margin at or above a clock would put the cutoff at or after "now" and delete everything.
        Assert.True(Validate(WithRetention(new FormatPredictorRetentionOptions { SafetyMarginDays = 30 })).Failed);
    }

    // February has 28 days: a one-month approved clock with a 28-day margin puts the cutoff at "now".
    [Fact]
    public void Validate_MarginAtOrAboveShortestApprovedClock_Fails()
    {
        Assert.True(Validate(WithRetention(new FormatPredictorRetentionOptions { ApprovedMonths = 1, SafetyMarginDays = 28 })).Failed);
        // A 27-day margin also tightens the existence re-check bound (30 - 27), so that is set to fit.
        Assert.True(Validate(new FormatPredictorOptions
        {
            Retention = new FormatPredictorRetentionOptions { ApprovedMonths = 1, SafetyMarginDays = 27 },
            Tracking = new FormatPredictorTrackingOptions { ExistenceRecheckDays = 2 },
        }).Succeeded);
    }

    [Fact]
    public void Validate_CeilingAboveGoogleLimit_Fails()
    {
        Assert.True(Validate(new FormatPredictorOptions { Quota = new() { SharedDailyUnits = 10_001 } }).Failed);
        Assert.True(Validate(new FormatPredictorOptions { Quota = new() { SearchDailyCalls = 101 } }).Failed);
        Assert.True(Validate(new FormatPredictorOptions { Quota = new() { BatchGetStatsDailyCalls = 10_001 } }).Failed);
        Assert.True(Validate(new FormatPredictorOptions
        {
            Quota = new() { SharedDailyUnits = 10_000, SearchDailyCalls = 100, BatchGetStatsDailyCalls = 10_000 }
        }).Succeeded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_ApprovedWithoutReference_Fails(string? reference)
    {
        var result = Validate(new FormatPredictorOptions { DerivedMetricsApproved = true, ApprovalReference = reference });

        Assert.True(result.Failed);
        Assert.Contains("FormatPredictor:ApprovalReference", result.FailureMessage);
    }

    [Fact]
    public void Validate_ApprovedWithReference_Succeeds()
    {
        Assert.True(Validate(new FormatPredictorOptions
        {
            DerivedMetricsApproved = true, ApprovalReference = "2027-03-01 ticket 12345"
        }).Succeeded);
    }

    // Slice 6 changed this rule: the live source is allowed, but never without its key. A blank key is missing,
    // because compose passes an unset YOUTUBE_API_KEY as an empty string. Checked while disabled too.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_YouTubeApiSourceWithoutKey_Fails(string? key)
    {
        var result = Validate(new FormatPredictorOptions { Source = FormatPredictorSource.YouTubeApi }, youTubeApiKey: key);

        Assert.True(result.Failed);
        Assert.Contains("Publishing:YouTube:ApiKey", result.FailureMessage);
    }

    [Fact]
    public void Validate_YouTubeApiSourceWithKey_Succeeds()
    {
        var live = new FormatPredictorOptions { Source = FormatPredictorSource.YouTubeApi };

        Assert.True(Validate(live, youTubeApiKey: "FIXTURE_KEY").Succeeded);
        var enabled = new FormatPredictorOptions { Source = FormatPredictorSource.YouTubeApi, Enabled = true };
        Assert.True(Validate(enabled, "Production", youTubeApiKey: "FIXTURE_KEY").Succeeded);
    }

    [Fact]
    public void Validate_EnabledFixtureInProduction_Fails()
    {
        var enabled = new FormatPredictorOptions { Enabled = true, Source = FormatPredictorSource.Fixture };

        Assert.True(Validate(enabled, "Production").Failed);
        Assert.True(Validate(enabled, "Development").Succeeded);
    }

    [Fact]
    public void Validate_PacificZoneUnresolvable_Fails()
    {
        var result = Validate(new FormatPredictorOptions(),
            resolver: id => throw new TimeZoneNotFoundException(id));

        Assert.True(result.Failed);
        Assert.Contains(FormatPredictorQuotaOptions.QuotaTimeZoneId, result.FailureMessage);
    }

    [Fact]
    public void Defaults_BothGatesOff()
    {
        var bound = new ConfigurationBuilder()
            .AddInMemoryCollection(FlattenFormatPredictorSection(FindAppsettingsPath()))
            .Build()
            .GetSection(FormatPredictorOptions.SectionName)
            .Get<FormatPredictorOptions>();

        Assert.NotNull(bound);
        Assert.False(bound.Enabled);
        Assert.False(bound.DerivedMetricsApproved);
        Assert.Null(bound.ApprovalReference);
        Assert.Equal(FormatPredictorSource.Fixture, bound.Source);
        // The JSON and the class defaults must not drift apart.
        var defaults = new FormatPredictorOptions();
        Assert.Equivalent(defaults.Quota, bound.Quota, strict: true);
        Assert.Equivalent(defaults.Retention, bound.Retention, strict: true);
        Assert.Equivalent(defaults.Enrolment, bound.Enrolment, strict: true);
        Assert.Equivalent(defaults.Discovery, bound.Discovery, strict: true);
        // Class defaults hold null lists while the JSON holds values, so compare what both resolve to.
        Assert.Equivalent(defaults.Tracking.ToThresholds(), bound.Tracking.ToThresholds(), strict: true);
        Assert.Equal(defaults.ConfirmApprovalRevoked, bound.ConfirmApprovalRevoked);
    }

    [Fact]
    public void Startup_InvalidOptions_HostFailsToStart()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FormatPredictor:Retention:MetadataDays"] = "45"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddFormatPredictorOptions(configuration);
        using var provider = services.BuildServiceProvider();

        // IStartupValidator is what the host runs during StartAsync for ValidateOnStart options.
        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());
        Assert.Contains("FormatPredictor:Retention:MetadataDays", ex.Message);
    }

    // The binder appends to a list that already holds items, so list defaults must stay out of the class
    // or the shipped three levels would bind as six.
    [Fact]
    public void Bind_ShippedTrackingBlock_ListsHoldExactlyShippedValues()
    {
        var bound = Bind(FlattenFormatPredictorSection(FindAppsettingsPath()));

        Assert.Equal([1_000L, 10_000L, 100_000L], bound.Tracking.Levels);
        Assert.Equal(
            [new DateOnly(2025, 3, 31), new DateOnly(2026, 8, 27), new DateOnly(2026, 11, 16)],
            bound.Tracking.ViewCountEpochs);
    }

    // The plan's promise: a new view-count change is one config line and no code.
    [Fact]
    public void Bind_OneExtraEpochKey_AddsExactlyOneEpoch()
    {
        var values = FlattenFormatPredictorSection(FindAppsettingsPath());
        values["FormatPredictor:Tracking:ViewCountEpochs:3"] = "2027-05-01";

        var bound = Bind(values);

        Assert.Equal(4, bound.Tracking.ViewCountEpochs!.Count);
        Assert.Equal(new DateOnly(2027, 5, 1), bound.Tracking.ViewCountEpochs[^1]);
        Assert.True(Validate(bound).Succeeded);
    }

    [Fact]
    public void Startup_ShippedAppsettings_PassValidation()
    {
        using var provider = BuildProvider(FlattenFormatPredictorSection(FindAppsettingsPath()));

        Assert.Null(Record.Exception(() => provider.GetRequiredService<IStartupValidator>().Validate()));
    }

    [Fact]
    public void Startup_InvalidTrackingOptions_HostFailsToStart()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            ["FormatPredictor:Tracking:ExistenceRecheckDays"] = "29"
        });

        var ex = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IStartupValidator>().Validate());
        Assert.Contains("FormatPredictor:Tracking:ExistenceRecheckDays", ex.Message);
    }

    private static FormatPredictorOptions Bind(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build()
            .GetSection(FormatPredictorOptions.SectionName).Get<FormatPredictorOptions>()!;

    private static ServiceProvider BuildProvider(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment("Development"));
        services.AddFormatPredictorOptions(configuration);
        return services.BuildServiceProvider();
    }

    // The test project has no JSON configuration provider, so read the section with System.Text.Json.
    private static Dictionary<string, string?> FlattenFormatPredictorSection(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var values = new Dictionary<string, string?>();
        Flatten(doc.RootElement.GetProperty(FormatPredictorOptions.SectionName),
            FormatPredictorOptions.SectionName, values);
        return values;
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string?> values)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                Flatten(property.Value, $"{prefix}:{property.Name}", values);
            }
            return;
        }
        if (element.ValueKind == JsonValueKind.Array)
        {
            var i = 0;
            foreach (var item in element.EnumerateArray())
            {
                Flatten(item, $"{prefix}:{i++}", values);
            }
            return;
        }
        values[prefix] = element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText();
    }

    private static string FindAppsettingsPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PBA.Api", "appsettings.json");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate src/PBA.Api/appsettings.json from the test directory.");
    }
}
