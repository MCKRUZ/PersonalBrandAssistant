using PBA.Application.Features.FormatPredictor.Queries;

namespace PBA.Application.Common.Interfaces;

public interface IFormatPredictorSettingsReader
{
    /// <summary>Current settings (read fresh from options on every call) and today's Google quota day.</summary>
    FormatPredictorSettingsView Read();
}
