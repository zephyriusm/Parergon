using Parergon.App.Services.Configuration;

namespace Parergon.App.Services.Diagnostics;

/// <summary>
/// 解析一次性启动参数 <c>--dev-mode on|off</c>（或 <c>--dev-mode=on|off</c>），
/// 并直接写回 <c>settings.json</c> 的唯一持久化状态源 <c>global.developerMode</c>。
/// </summary>
public static class DeveloperModeCommandLineOptions
{
    private const string OptionName   = "--dev-mode";
    private const string OptionPrefix = "--dev-mode=";

    /// <summary>
    /// 从命令行参数中提取最后一次出现的 <c>--dev-mode</c> 设定并剥离该参数；未指定时返回 <see langword="null"/>。
    /// </summary>
    public static bool? TryExtract(IReadOnlyList<string>? args, out string[] remainingArgs)
    {
        if (args is null || args.Count == 0)
        {
            remainingArgs = [];
            return null;
        }

        bool?      parsed    = null;
        var        remaining = new List<string>(args.Count);
        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (string.Equals(token, OptionName, StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Count || !TryParseState(args[i + 1], out var value))
                {
                    throw new ArgumentException(
                        "Option '--dev-mode' requires 'on' or 'off' (for example: --dev-mode on).");
                }

                parsed = value;
                i++;
                continue;
            }

            if (token.StartsWith(OptionPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var rawValue = token[OptionPrefix.Length..];
                if (!TryParseState(rawValue, out var value))
                {
                    throw new ArgumentException(
                        $"Invalid value '{rawValue}' for '--dev-mode'. Expected 'on' or 'off'.");
                }

                parsed = value;
                continue;
            }

            remaining.Add(token);
        }

        remainingArgs = [.. remaining];
        return parsed;
    }

    /// <summary>
    /// 若命令行包含 <c>--dev-mode on|off</c>，立即将其同步持久化至配置服务。
    /// </summary>
    public static bool? ApplyIfPresent(
        IReadOnlyList<string>? args,
        ApplicationConfigurationService configuration,
        out string[] remainingArgs)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var state = TryExtract(args, out remainingArgs);
        if (state is { } enabled)
        {
            configuration.SetDeveloperMode(enabled);
        }

        return state;
    }

    private static bool TryParseState(string? raw, out bool enabled)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            enabled = false;
            return false;
        }

        switch (raw.Trim().ToLowerInvariant())
        {
            case "on" or "true" or "1":
                enabled = true;
                return true;
            case "off" or "false" or "0":
                enabled = false;
                return true;
            default:
                enabled = false;
                return false;
        }
    }
}
