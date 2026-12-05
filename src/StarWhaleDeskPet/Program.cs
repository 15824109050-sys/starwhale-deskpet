using System.Diagnostics;
using System.Globalization;
using StarWhaleDeskPet.App;
using StarWhaleDeskPet.Core;

namespace StarWhaleDeskPet;

internal readonly record struct LaunchOptions(
    PetCharacterId PrimaryCharacter,
    bool LaunchBoth,
    int? SmokeTestMs);

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        RunLaunchFlow(
            args,
            Environment.ProcessPath,
            AppContext.BaseDirectory,
            static startInfo =>
            {
                using var child = Process.Start(startInfo);
                return child is not null;
            },
            RunSingleInstance);
    }

    internal static bool RunLaunchFlow(
        string[]? args,
        string? processPath,
        string baseDirectory,
        Func<ProcessStartInfo, bool> launchCompanion,
        Func<PetCharacterId, int?, bool> runPrimary)
    {
        var options = ParseLaunchOptions(args, processPath);
        if (options.LaunchBoth)
        {
            TryLaunchCompanionAstra(processPath, baseDirectory, options.SmokeTestMs, launchCompanion);
        }

        return runPrimary(options.PrimaryCharacter, options.SmokeTestMs);
    }

    private static bool RunSingleInstance(PetCharacterId character, int? smokeTestMs)
    {
        string mutexName = GetSingleInstanceMutexName(character);

        using var singleInstance = new Mutex(true, mutexName, out bool createdNew);
        if (!createdNew)
        {
            return false;
        }

        ApplicationConfiguration.Initialize();

        string configPath = AppConfig.GetConfigPathForCharacter(character);
        var config = AppConfig.LoadForCharacter(character, configPath);

        using var ctx = new PetApplicationContext(config, configPath, smokeTestMs);
        Application.Run(ctx);
        return true;
    }

    internal static string GetSingleInstanceMutexName(PetCharacterId character) =>
        character == PetCharacterId.Whale
            ? @"Local\StarWhaleDeskPet.OSS.SingleInstance.Whale"
            : @"Local\StarWhaleDeskPet.OSS.SingleInstance.Astra";

    internal static LaunchOptions ParseLaunchOptions(string[]? args, string? processPath = null)
    {
        string[] safeArgs = args ?? [];
        int? smokeTestMs = ParseSmokeTestMs(safeArgs);

        for (int i = 0; i < safeArgs.Length; i++)
        {
            string arg = safeArgs[i];
            if (string.Equals(arg, "--both", StringComparison.OrdinalIgnoreCase))
            {
                return new LaunchOptions(PetCharacterId.Whale, LaunchBoth: true, smokeTestMs);
            }
            if (string.Equals(arg, "--astra", StringComparison.OrdinalIgnoreCase))
            {
                return new LaunchOptions(PetCharacterId.Astra, LaunchBoth: false, smokeTestMs);
            }
            if (string.Equals(arg, "--whale", StringComparison.OrdinalIgnoreCase))
            {
                return new LaunchOptions(PetCharacterId.Whale, LaunchBoth: false, smokeTestMs);
            }

            if (string.Equals(arg, "--character", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "-c", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < safeArgs.Length &&
                    TryParseCharacterToken(safeArgs[i + 1], out var parsedCharacter, out bool launchBoth))
                {
                    return new LaunchOptions(parsedCharacter, launchBoth, smokeTestMs);
                }
                continue;
            }

            if (TryExtractFlagValue(arg, "--character=", out string inlineValue) ||
                TryExtractFlagValue(arg, "-c=", out inlineValue))
            {
                if (TryParseCharacterToken(inlineValue, out var parsedCharacter, out bool launchBoth))
                {
                    return new LaunchOptions(parsedCharacter, launchBoth, smokeTestMs);
                }
            }
        }

        string exeName = Path.GetFileNameWithoutExtension(processPath ?? "");
        if (exeName.Contains("astra", StringComparison.OrdinalIgnoreCase))
        {
            return new LaunchOptions(PetCharacterId.Astra, LaunchBoth: false, smokeTestMs);
        }

        return new LaunchOptions(PetCharacterId.Whale, LaunchBoth: false, smokeTestMs);
    }

    internal static ProcessStartInfo? BuildCompanionAstraStartInfo(
        string? processPath,
        string baseDirectory,
        int? smokeTestMs,
        Func<string, bool>? fileExists = null)
    {
        var launchTarget = ResolveCompanionLaunchTarget(processPath, baseDirectory, fileExists);
        if (launchTarget is null)
        {
            return null;
        }

        string workingDir = string.IsNullOrWhiteSpace(baseDirectory)
            ? (Path.GetDirectoryName(launchTarget.Value.FileName) ?? string.Empty)
            : baseDirectory;

        var startInfo = new ProcessStartInfo
        {
            FileName = launchTarget.Value.FileName,
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (!string.IsNullOrWhiteSpace(launchTarget.Value.EntryDllPath))
        {
            startInfo.ArgumentList.Add(launchTarget.Value.EntryDllPath);
        }
        startInfo.ArgumentList.Add("--character");
        startInfo.ArgumentList.Add("astra");
        if (smokeTestMs.HasValue)
        {
            startInfo.ArgumentList.Add("--smoke-test-ms");
            startInfo.ArgumentList.Add(smokeTestMs.Value.ToString(CultureInfo.InvariantCulture));
        }

        return startInfo;
    }

    internal static bool TryLaunchCompanionAstra(
        string? processPath,
        string baseDirectory,
        int? smokeTestMs,
        Func<ProcessStartInfo, bool> launchCompanion,
        Func<string, bool>? fileExists = null)
    {
        var startInfo = BuildCompanionAstraStartInfo(processPath, baseDirectory, smokeTestMs, fileExists);
        if (startInfo is null)
        {
            return false;
        }

        try
        {
            return launchCompanion(startInfo);
        }
        catch
        {
            return false;
        }
    }

    private static (string FileName, string? EntryDllPath)? ResolveCompanionLaunchTarget(
        string? processPath,
        string baseDirectory,
        Func<string, bool>? fileExists)
    {
        if (!string.IsNullOrWhiteSpace(processPath) && !IsDotNetHostPath(processPath))
        {
            return (processPath, null);
        }

        var exists = fileExists ?? File.Exists;
        if (!string.IsNullOrWhiteSpace(baseDirectory))
        {
            string exeCandidate = Path.Combine(baseDirectory, "StarWhaleDeskPet.exe");
            if (exists(exeCandidate))
            {
                return (exeCandidate, null);
            }

            if (!string.IsNullOrWhiteSpace(processPath) && IsDotNetHostPath(processPath))
            {
                string dllCandidate = Path.Combine(baseDirectory, "StarWhaleDeskPet.dll");
                if (exists(dllCandidate))
                {
                    return (processPath, dllCandidate);
                }
            }
        }

        return null;
    }

    private static bool IsDotNetHostPath(string path)
    {
        string fileName = Path.GetFileName(path);
        return string.Equals(fileName, "dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fileName, "dotnet", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseCharacterToken(string token, out PetCharacterId character, out bool launchBoth)
    {
        if (token.Equals("both", StringComparison.OrdinalIgnoreCase))
        {
            character = PetCharacterId.Whale;
            launchBoth = true;
            return true;
        }
        if (token.Equals("astra", StringComparison.OrdinalIgnoreCase))
        {
            character = PetCharacterId.Astra;
            launchBoth = false;
            return true;
        }
        if (token.Equals("whale", StringComparison.OrdinalIgnoreCase))
        {
            character = PetCharacterId.Whale;
            launchBoth = false;
            return true;
        }

        character = PetCharacterId.Whale;
        launchBoth = false;
        return false;
    }

    private static bool TryExtractFlagValue(string arg, string prefix, out string value)
    {
        if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = arg[prefix.Length..];
            return value.Length > 0;
        }

        value = string.Empty;
        return false;
    }

    private static int? ParseSmokeTestMs(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--smoke-test-ms", StringComparison.OrdinalIgnoreCase) &&
                i + 1 < args.Length &&
                int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) &&
                ms is >= 300 and <= 30_000)
            {
                return ms;
            }
            if (TryExtractFlagValue(args[i], "--smoke-test-ms=", out string inlineValue) &&
                int.TryParse(inlineValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int inlineMs) &&
                inlineMs is >= 300 and <= 30_000)
            {
                return inlineMs;
            }
        }
        return null;
    }
}
