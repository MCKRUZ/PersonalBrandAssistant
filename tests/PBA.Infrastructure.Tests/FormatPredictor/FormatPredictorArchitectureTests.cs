using System.Reflection;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// No Format Predictor type may hold, take or return the OAuth YouTube client or any Google SDK type.
// The seam is the only road to YouTube; this keeps a second road from being built quietly.
// Slice 6 changed this rule on purpose: the live client and its three helpers ARE that road, so they
// alone may use Google SDK types. The OAuth client stays banned for them too.
//
// BASIS: member signatures only (fields, constructor and method parameters, properties, returns), across
// nested and compiler-generated types. A local variable typed only inside a method body is not visible.
public class FormatPredictorArchitectureTests
{
    private static readonly string[] FeatureNamespaces =
    [
        "PBA.Infrastructure.Services.FormatPredictor",
        "PBA.Application.Features.FormatPredictor",
        "PBA.Domain.Entities.FormatPredictor",
    ];

    private static readonly Type[] SharedSeamTypes =
    [
        typeof(IPublicChannelDataSource), typeof(IQuotaGuard), typeof(PublicChannelErrorCodes),
        typeof(SearchRequest), typeof(SearchPage), typeof(SearchHit), typeof(ChannelFacts),
        typeof(UploadsPage), typeof(UploadItem), typeof(VideoStats), typeof(VideoDetails),
        typeof(FormatPredictorOptions), typeof(FormatPredictorQuotaOptions), typeof(FormatPredictorRetentionOptions),
        typeof(FormatPredictorEnrolmentOptions), typeof(FormatPredictorDiscoveryOptions),
        typeof(FormatPredictorTrackingOptions),
        typeof(FormatPredictorOptionsValidator),
    ];

    private static readonly Type[] LiveClientTypes =
    [
        typeof(YouTubePublicChannelDataSource), typeof(YouTubePublicMappings), typeof(YouTubeErrorMapping),
        typeof(ApiKeyHeader),
    ];

    private const BindingFlags All =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void Architecture_FormatPredictorNeverReferencesOAuthClientOrGoogleSdk()
    {
        var assemblies = new[] { typeof(QuotaGuard).Assembly, typeof(IQuotaGuard).Assembly, typeof(QuotaLedgerEntry).Assembly };
        var types = assemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => FeatureNamespaces.Any(ns => (t.Namespace ?? "").StartsWith(ns, StringComparison.Ordinal)))
            .Concat(SharedSeamTypes)
            .Distinct()
            .ToList();

        var violations = types.SelectMany(Violations).ToList();

        Assert.True(types.Count > 10, $"scan visited only {types.Count} types");
        Assert.Empty(violations);
    }

    [Fact]
    public void Inspector_FlagsAForbiddenField()
    {
        Assert.NotEmpty(Violations(typeof(SampleWithOAuthClient)));
    }

    private static IEnumerable<string> Violations(Type type)
    {
        var referenced = type.GetFields(All).Select(f => f.FieldType)
            .Concat(type.GetProperties(All).Select(p => p.PropertyType))
            .Concat(type.GetConstructors(All).SelectMany(c => c.GetParameters()).Select(p => p.ParameterType))
            .Concat(type.GetMethods(All).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)));
        var liveClient = IsLiveClient(type);
        return referenced.SelectMany(Unwrap)
            .Where(t => t == typeof(IYouTubeApiClient) || (!liveClient && IsGoogleSdk(t)))
            .Select(t => $"{type.FullName} -> {t.FullName}");
    }

    // Nested and compiler-generated types (lambdas, async state machines) belong to their declaring type.
    private static bool IsLiveClient(Type type) =>
        LiveClientTypes.Contains(type) || (type.DeclaringType is { } outer && IsLiveClient(outer));

    [Fact]
    public void Inspector_FlagsGoogleSdkOutsideTheLiveClient()
    {
        Assert.NotEmpty(Violations(typeof(SampleWithGoogleSdk)));
    }

    private static IEnumerable<Type> Unwrap(Type type)
    {
        if (type.HasElementType)
        {
            return Unwrap(type.GetElementType()!);
        }

        return type.IsGenericType
            ? type.GetGenericArguments().SelectMany(Unwrap).Prepend(type)
            : [type];
    }

    private static bool IsGoogleSdk(Type type) =>
        (type.Assembly.GetName().Name ?? "").StartsWith("Google.Apis", StringComparison.Ordinal);

    private sealed class SampleWithGoogleSdk
    {
        public Google.Apis.YouTube.v3.YouTubeService? Service { get; init; }
    }

    private sealed class SampleWithOAuthClient
    {
        private readonly Task<IReadOnlyList<IYouTubeApiClient>>? _client = null;

        public bool HasClient => _client is not null;
    }
}
