using System.IO;
using System.Text;
using System.Text.RegularExpressions;

using static AllInOne.Core.HostText;

namespace AllInOne.Modules.Zapret;

/// <summary>
/// Превращает стратегию general*.bat в команду запуска zapret — то же, что делает service.bat
/// при установке службы, но без cmd: строки с «^» в конце склеиваются, «^!» становится «!»,
/// переменные %BIN%, %LISTS%, %GameFilter…% раскрываются, кавычки снимаются.
/// Запускать сами bat нельзя: они вызывают service.bat (проверка обновлений, pause при
/// установленной службе), а это зависание скрытого окна.
/// </summary>
public static partial class BatStrategyParser
{
    /// <summary>Порт-заглушка, как в service.bat: «выключенный» Game Filter не должен ловить ничего.</summary>
    public const string DisabledPort = "12";

    public sealed record Variables(string Root, string GameFilterTcp, string GameFilterUdp, string YoutubeWsMode = "ws-disorder")
    {
        public string Bin => Path.Combine(Root, "bin") + "\\";
        public string Lists => Path.Combine(Root, "lists") + "\\";
        public string Lua => Path.Combine(Root, "lua") + "\\";
    }

    public sealed record Command(string Executable, IReadOnlyList<string> Arguments);

    public static IReadOnlyList<string> ParseFile(string batPath, Variables vars) =>
        ParseCommand(File.ReadAllText(batPath, Encoding.UTF8), vars).Arguments;

    public static IReadOnlyList<string> Parse(string batText, Variables vars) =>
        ParseCommand(batText, vars).Arguments;

    public static Command ParseCommand(string batText, Variables vars)
    {
        var lines = batText.Replace("\r\n", "\n").Split('\n');

        // Ищем строку запуска ядра и склеиваем её с продолжениями («^» в конце строки).
        var start = Array.FindIndex(lines, l => LaunchLine().IsMatch(l));
        if (start < 0) throw new FormatException(Tr("В файле стратегии нет запуска winws.exe или winws2.exe."));
        var launch = LaunchLine().Match(lines[start]);

        var sb = new StringBuilder();
        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd();
            // service.bat reads with FOR /F, which skips blank lines inside the command.
            if (line.Length == 0) continue;
            var continues = line.EndsWith('^') && !line.EndsWith("^^", StringComparison.Ordinal);
            if (continues) line = line[..^1];
            sb.Append(line).Append(' ');
            if (!continues) break;
        }

        var command = sb.ToString();
        var tail = command[launch.Length..];

        // Экранирование cmd: «^x» → «x» (в стратегиях встречается «^!»).
        tail = CaretEscape().Replace(tail, "$1");
        tail = Expand(tail, vars);
        return new Command(launch.Groups[1].Value.ToLowerInvariant(), Tokenize(tail));
    }

    private static string Expand(string text, Variables vars)
    {
        var (wsOptions, wsProfile) = YoutubeWsArguments(vars);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["BIN"] = vars.Bin,
            ["LISTS"] = vars.Lists,
            ["LUA"] = vars.Lua,
            ["~dp0"] = vars.Root.TrimEnd('\\') + "\\",
            ["GameFilter"] = vars.GameFilterTcp != DisabledPort ? vars.GameFilterTcp : vars.GameFilterUdp,
            ["GameFilterTCP"] = vars.GameFilterTcp,
            ["GameFilterUDP"] = vars.GameFilterUdp,
            ["YoutubeWSOptions"] = wsOptions,
            ["YoutubeWSProfile"] = wsProfile,
        };

        return VariableRef().Replace(text, m =>
        {
            var name = m.Groups[1].Value;
            if (map.TryGetValue(name, out var value)) return value;
            throw new FormatException(Fmt($"Стратегия использует неизвестную переменную %{name}% — возможно, формат zapret изменился."));
        });
    }

    // Defaults and mode names match service.bat from zapret-discord-youtube 2.0.0.
    private static (string Options, string Profile) YoutubeWsArguments(Variables vars)
    {
        var actions = vars.YoutubeWsMode.ToLowerInvariant() switch
        {
            "ws-disorder" => "--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero",
            "ws-disorder2" => "--lua-desync=multidisorder:pos=1,sld+2,midsld+2,endhost-3:ip_id=zero",
            "ws-fake" => "--lua-desync=fake:blob=gz:tcp_seq=-10000:tcp_ack=-66000:ip_id=zero:repeats=5 "
                + "--lua-desync=multidisorder:pos=1,midsld:ip_id=zero",
            _ => "",
        };
        if (actions.Length == 0) return ("", "");

        var options = $"--wf-tcp-empty=1 --ipcache-hostname=1 --lua-init=@\"{vars.Lua}wssize-compensate.lua\" "
            + $"--lua-init=@\"{vars.Lua}wssize-retry.lua\"";
        if (vars.YoutubeWsMode.Equals("ws-fake", StringComparison.OrdinalIgnoreCase))
            options += " --blob=gz:0x00000000";
        var profile = "--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all "
            + "--in-range=-s1 --lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x "
            + $"--lua-desync=wssize:wsize=1:scale=1 --payload=tls_client_hello {actions} --new";
        return (options, profile);
    }

    /// <summary>Разбор командной строки по правилам Windows: пробелы делят аргументы, кавычки снимаются.</summary>
    internal static List<string> Tokenize(string text)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        var any = false;

        foreach (var c in text)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (any || current.Length > 0) result.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else
            {
                current.Append(c);
            }
        }
        if (any || current.Length > 0) result.Add(current.ToString());
        return result;
    }

    /// <summary>
    /// Командная строка для binPath службы: значения с пробелами берутся в кавычки после «=»,
    /// как делает service.bat (--hostlist="C:\path\list.txt").
    /// </summary>
    public static string ToCommandLine(IEnumerable<string> args) =>
        string.Join(' ', args.Select(QuoteArg));

    private static string QuoteArg(string arg)
    {
        if (!arg.Contains(' ') && !arg.Contains('\t')) return arg;
        var eq = arg.IndexOf('=');
        return eq > 0 && arg.StartsWith("--", StringComparison.Ordinal)
            ? $"{arg[..(eq + 1)]}\"{arg[(eq + 1)..]}\""
            : $"\"{arg}\"";
    }

    /// <summary>Сортировка стратегий как в service.bat: числа сравниваются как числа (ALT2 раньше ALT10).</summary>
    public static IEnumerable<string> NaturalSort(IEnumerable<string> names) =>
        names.OrderBy(n => Digits().Replace(n, m => m.Value.PadLeft(8, '0')), StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\^(.)")]
    private static partial Regex CaretEscape();

    [GeneratedRegex(@"^\s*@?start\b.*?(?:%BIN%|[\\/]|"")(winws2?\.exe)""", RegexOptions.IgnoreCase)]
    private static partial Regex LaunchLine();

    [GeneratedRegex(@"%([~A-Za-z0-9_]+)%")]
    private static partial Regex VariableRef();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();
}
