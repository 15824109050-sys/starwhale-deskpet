using System.Diagnostics;
using System.Drawing;
using StarWhaleDeskPet.Core;
using Xunit;

namespace StarWhaleDeskPet.Tests;

public sealed class LaunchOptionsTests
{
    [Theory]
    [InlineData("--both", null)]
    [InlineData("--BOTH", null)]
    [InlineData("--character", "both")]
    [InlineData("-c", "both")]
    [InlineData("--character=both", null)]
    [InlineData("-c=BOTH", null)]
    public void ParseLaunchOptions_RecognizesDualLaunchFlags(string arg0, string? arg1)
    {
        string[] args = arg1 is null ? [arg0] : [arg0, arg1];
        var opts = Program.ParseLaunchOptions(args, @"C:\Example\App\StarWhaleDeskPet.exe");

        Assert.Equal(PetCharacterId.Whale, opts.PrimaryCharacter);
        Assert.True(opts.LaunchBoth);
        Assert.Null(opts.SmokeTestMs);
    }

    [Theory]
    [InlineData("--whale", null, PetCharacterId.Whale)]
    [InlineData("--astra", null, PetCharacterId.Astra)]
    [InlineData("--character", "whale", PetCharacterId.Whale)]
    [InlineData("--character", "astra", PetCharacterId.Astra)]
    [InlineData("-c", "astra", PetCharacterId.Astra)]
    [InlineData("--character=astra", null, PetCharacterId.Astra)]
    public void ParseLaunchOptions_PreservesSingleCharacterFlags(string arg0, string? arg1, PetCharacterId expected)
    {
        string[] args = arg1 is null ? [arg0] : [arg0, arg1];
        var opts = Program.ParseLaunchOptions(args, @"C:\Example\App\StarWhaleDeskPet.exe");

        Assert.Equal(expected, opts.PrimaryCharacter);
        Assert.False(opts.LaunchBoth);
    }

    [Fact]
    public void ParseLaunchOptions_FallsBackToExeNameWhenNoCharacterArg()
    {
        var astraByExe = Program.ParseLaunchOptions([], @"C:\Example\App\AstraDeskPet.exe");
        var whaleDefault = Program.ParseLaunchOptions([], @"C:\Example\App\StarWhaleDeskPet.exe");

        Assert.Equal(PetCharacterId.Astra, astraByExe.PrimaryCharacter);
        Assert.False(astraByExe.LaunchBoth);
        Assert.Equal(PetCharacterId.Whale, whaleDefault.PrimaryCharacter);
        Assert.False(whaleDefault.LaunchBoth);
    }

    [Fact]
    public void ParseLaunchOptions_ParsesSmokeTestMsAlongWithBoth()
    {
        var opts = Program.ParseLaunchOptions(["--both", "--smoke-test-ms", "1500"]);

        Assert.Equal(PetCharacterId.Whale, opts.PrimaryCharacter);
        Assert.True(opts.LaunchBoth);
        Assert.Equal(1500, opts.SmokeTestMs);

        var outOfRange = Program.ParseLaunchOptions(["--both", "--smoke-test-ms", "50"]);
        Assert.Null(outOfRange.SmokeTestMs);
    }

    [Fact]
    public void BuildCompanionAstraStartInfo_UsesShellExecuteFalseAndBaseDirectory()
    {
        var startInfo = Program.BuildCompanionAstraStartInfo(
            @"C:\Example\Build\StarWhaleDeskPet.exe",
            @"C:\Example\Build",
            smokeTestMs: null);

        Assert.NotNull(startInfo);
        Assert.Equal(@"C:\Example\Build\StarWhaleDeskPet.exe", startInfo!.FileName);
        Assert.Equal(@"C:\Example\Build", startInfo.WorkingDirectory);
        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.CreateNoWindow);
        Assert.Equal(["--character", "astra"], startInfo.ArgumentList);
    }

    [Fact]
    public void ParseLaunchOptions_DoesNotSwallowNextFlagWhenCharacterValueIsInvalid()
    {
        var opts = Program.ParseLaunchOptions(["--character", "--astra"], @"C:\Example\App\StarWhaleDeskPet.exe");

        Assert.Equal(PetCharacterId.Astra, opts.PrimaryCharacter);
        Assert.False(opts.LaunchBoth);
    }

    [Fact]
    public void BuildCompanionAstraStartInfo_ForwardsSmokeTestMsAndHandlesDotNetHostFallbacks()
    {
        string expectedExe = Path.Combine(@"C:\Example\Build", "StarWhaleDeskPet.exe");
        var apphostStartInfo = Program.BuildCompanionAstraStartInfo(
            @"C:\Example\Dotnet\dotnet.exe",
            @"C:\Example\Build",
            smokeTestMs: 1200,
            fileExists: p => string.Equals(p, expectedExe, StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(apphostStartInfo);
        Assert.Equal(expectedExe, apphostStartInfo!.FileName);
        Assert.Equal(["--character", "astra", "--smoke-test-ms", "1200"], apphostStartInfo.ArgumentList);

        string expectedDll = Path.Combine(@"C:\Example\Build", "StarWhaleDeskPet.dll");
        var dllStartInfo = Program.BuildCompanionAstraStartInfo(
            @"C:\Example\Dotnet\dotnet.exe",
            @"C:\Example\Build",
            smokeTestMs: 1200,
            fileExists: p => string.Equals(p, expectedDll, StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(dllStartInfo);
        Assert.Equal(@"C:\Example\Dotnet\dotnet.exe", dllStartInfo!.FileName);
        Assert.Equal([expectedDll, "--character", "astra", "--smoke-test-ms", "1200"], dllStartInfo.ArgumentList);

        var missing = Program.BuildCompanionAstraStartInfo(
            @"C:\Example\Dotnet\dotnet.exe",
            @"C:\Example\Build",
            smokeTestMs: null,
            fileExists: _ => false);
        Assert.Null(missing);
    }

    [Fact]
    public void RunLaunchFlow_WithBoth_LaunchesAstraBeforeWhalePrimary()
    {
        var callOrder = new List<string>();
        ProcessStartInfo? capturedStartInfo = null;
        PetCharacterId? primaryCharacter = null;

        bool result = Program.RunLaunchFlow(
            ["--both"],
            @"C:\Example\Build\StarWhaleDeskPet.exe",
            @"C:\Example\Build",
            launchCompanion: psi =>
            {
                callOrder.Add("companion");
                capturedStartInfo = psi;
                return true;
            },
            runPrimary: (character, _) =>
            {
                callOrder.Add("primary");
                primaryCharacter = character;
                return true;
            });

        Assert.True(result);
        Assert.Equal(["companion", "primary"], callOrder);
        Assert.NotNull(capturedStartInfo);
        Assert.Equal(["--character", "astra"], capturedStartInfo!.ArgumentList);
        Assert.Equal(PetCharacterId.Whale, primaryCharacter);
    }

    [Fact]
    public void RunLaunchFlow_WithBoth_ContinuesWhalePrimaryWhenCompanionLaunchThrows()
    {
        PetCharacterId? primaryCharacter = null;

        bool result = Program.RunLaunchFlow(
            ["--character", "both"],
            @"C:\Example\Build\StarWhaleDeskPet.exe",
            @"C:\Example\Build",
            launchCompanion: _ => throw new InvalidOperationException("simulated spawn failure"),
            runPrimary: (character, _) =>
            {
                primaryCharacter = character;
                return true;
            });

        Assert.True(result);
        Assert.Equal(PetCharacterId.Whale, primaryCharacter);
    }

    [Fact]
    public void RunLaunchFlow_WithSingleCharacter_DoesNotSpawnCompanion()
    {
        bool companionCalled = false;
        PetCharacterId? primaryCharacter = null;

        Program.RunLaunchFlow(
            ["--character", "astra"],
            @"C:\Example\Build\StarWhaleDeskPet.exe",
            @"C:\Example\Build",
            launchCompanion: _ =>
            {
                companionCalled = true;
                return true;
            },
            runPrimary: (character, _) =>
            {
                primaryCharacter = character;
                return true;
            });

        Assert.False(companionCalled);
        Assert.Equal(PetCharacterId.Astra, primaryCharacter);
    }

    [Fact]
    public void SingleInstanceMutexNames_AreDistinctPerCharacter()
    {
        string whaleMutex = Program.GetSingleInstanceMutexName(PetCharacterId.Whale);
        string astraMutex = Program.GetSingleInstanceMutexName(PetCharacterId.Astra);

        Assert.NotEqual(whaleMutex, astraMutex);
        Assert.Contains("Whale", whaleMutex, StringComparison.Ordinal);
        Assert.Contains("Astra", astraMutex, StringComparison.Ordinal);
    }

    [Fact]
    public void DualDesktopIcon_ExistsInOutputRoot_AndContainsAllRequiredSizes()
    {
        string iconPath = Path.Combine(AppContext.BaseDirectory, "starwhale_both.ico");
        Assert.True(File.Exists(iconPath), $"Expected icon at {iconPath}");

        using var fs = File.OpenRead(iconPath);
        using var br = new BinaryReader(fs);

        ushort reserved = br.ReadUInt16();
        ushort type = br.ReadUInt16();
        ushort count = br.ReadUInt16();

        Assert.Equal(0, reserved);
        Assert.Equal(1, type);
        Assert.Equal(6, count);

        var sizes = new HashSet<int>();
        for (int i = 0; i < count; i++)
        {
            byte w = br.ReadByte();
            byte h = br.ReadByte();
            _ = br.ReadByte(); // color count
            _ = br.ReadByte(); // reserved
            _ = br.ReadUInt16(); // planes
            ushort bitCount = br.ReadUInt16();
            uint bytesInRes = br.ReadUInt32();
            uint imageOffset = br.ReadUInt32();

            int dimW = w == 0 ? 256 : w;
            int dimH = h == 0 ? 256 : h;
            Assert.Equal(dimW, dimH);
            Assert.Equal(32, bitCount);
            Assert.True(bytesInRes > 0);
            Assert.True(imageOffset + bytesInRes <= fs.Length);
            sizes.Add(dimW);
        }

        Assert.Equal([16, 32, 48, 64, 128, 256], sizes.OrderBy(s => s).ToArray());

        using var loadedIcon = new Icon(iconPath);
        Assert.True(loadedIcon.Width > 0 && loadedIcon.Height > 0);
    }
}
