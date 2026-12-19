using Xunit;
namespace Reacao.OpenFoam.Tests;

/// <summary>Localização pelo etc/bashrc (ADR 0230, decisão 9), com instalações falsas numa pasta temporária.</summary>
public class OpenFoamLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "reacao-of-loc-" + Guid.NewGuid().ToString("N"));

    private string Fake(string folder, string versionLine)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(Path.Combine(dir, "etc"));
        File.WriteAllText(Path.Combine(dir, "etc", "bashrc"), $"# ambiente\n{versionLine}\nexport WM_PROJECT=OpenFOAM\n");
        return dir;
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Fact]
    public void Reads_line_and_version_from_bashrc()
    {
        var esi = OpenFoamLocator.Inspect(Fake("openfoam2606", "export WM_PROJECT_VERSION=v2606"))!;
        Assert.Equal((OpenFoamLine.OpenCfd, "v2606", true), (esi.Line, esi.Version, esi.IsTested));
        var org = OpenFoamLocator.Inspect(Fake("openfoam12", "export WM_PROJECT_VERSION=12"))!;
        Assert.Equal((OpenFoamLine.Foundation, "12", true), (org.Line, org.Version, org.IsTested));
        Assert.False(OpenFoamLocator.Inspect(Fake("openfoam2312", "export WM_PROJECT_VERSION=v2312"))!.IsTested);
        Assert.False(OpenFoamLocator.Inspect(Fake("openfoam10", "WM_PROJECT_VERSION=10"))!.IsTested);
        Assert.Null(OpenFoamLocator.Inspect(Path.Combine(_root, "nada")));
    }

    [Fact]
    public void Order_configured_then_environment_then_newest_tested()
    {
        Fake("openfoam2406", "export WM_PROJECT_VERSION=v2406");
        Fake("openfoam2606", "export WM_PROJECT_VERSION=v2606");
        Fake("openfoam2312", "export WM_PROJECT_VERSION=v2312");
        var none = (Func<string, string?>)(_ => null);
        Assert.Equal("v2606", OpenFoamLocator.Locate(environment: none, roots: [_root])!.Version);

        var env = Fake("outro", "export WM_PROJECT_VERSION=13");
        Assert.Equal("13", OpenFoamLocator.Locate(environment: n => n == "REACAO_OPENFOAM" ? env : null, roots: [_root])!.Version);
        var configured = Path.Combine(_root, "openfoam2406", "etc", "bashrc");
        Assert.Equal("v2406", OpenFoamLocator.Locate(configured, n => n == "REACAO_OPENFOAM" ? env : null, [_root])!.Version);
        Assert.Null(OpenFoamLocator.Locate(environment: none, roots: [Path.Combine(_root, "vazia")]));
    }

    [Fact]
    public void BlueCfd_installation_inside_program_files()
    {
        Fake(Path.Combine("blueCFD-Core-2024", "OpenFOAM-12"), "export WM_PROJECT_VERSION=12");
        var found = OpenFoamLocator.Locate(environment: _ => null, roots: [_root])!;
        Assert.Equal((OpenFoamLine.Foundation, OpenFoamHost.BlueCfd), (found.Line, found.Host));
    }
}
