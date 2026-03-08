using GowEditor.Serialization;

namespace GowEditor.Tests;

/// <summary>
/// Scoped helper for controlling ParseLog state within a test.
/// Use <see cref="For"/> to enable named logging, <see cref="Disabled"/> to suppress it.
/// </summary>
internal sealed class TestParseLog : IDisposable
{
    private readonly string? _prevPrefix;
    private readonly bool _prevDisabled;

    private TestParseLog(string? prefix, bool disabled)
    {
        _prevPrefix = ParseLog.SetTestPrefix(prefix);
        _prevDisabled = ParseLog.SetThreadDisabled(disabled);
    }

    /// <summary>
    /// Enables parse logging for this test under {testName}_{wadName}_{resource} directory layout.
    /// No-op if GOW_PARSE_LOG_DIR is not set.
    /// </summary>
    public static TestParseLog For(string testName) => new(testName, disabled: false);

    /// <summary>
    /// Suppresses parse logging for this scope (bulk/AllWads tests, temp-file reimports).
    /// </summary>
    public static TestParseLog Disabled() => new(prefix: null, disabled: true);

    public void Dispose()
    {
        ParseLog.SetTestPrefix(_prevPrefix);
        ParseLog.SetThreadDisabled(_prevDisabled);
    }
}
