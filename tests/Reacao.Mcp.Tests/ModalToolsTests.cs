using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Modal e caso sísmico para o assistente. Pilar em balanço de 3 m sem massa própria, com 10 t no topo (carga de
/// 98,0665 kN convertida em massa): oscilador de um grau de liberdade por direção, T = 2π·√(m/k) com k = 3EI/h³
/// (Chopra, Dynamics of Structures, 4. ed., 2012, cap. 1 e 2). Com espectro constante S_a e um modo levando toda a massa
/// da direção, o cortante na base é m·S_a (cap. 13).
/// </summary>
public sealed class ModalToolsTests
{
    private const double H = 3, E = 25e6, Mass = 10, Sa = 2;
    private const double Iy = 0.004, Iz = 0.002;

    private static string Save(bool seismic)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, H);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("pilar", 0.16, Iy, Iz, 0.003), new Material("C25", E, ShearModulus: E / 2.4)));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        var load = new LoadCase("G");
        load.Add(new NodalLoad(m.GetNode(2), Fz: -Mass * 9.80665));
        m.AddLoadCase(load);
        m.Analysis = m.Analysis with
        {
            Modal = m.Analysis.Modal with { Modes = 3, MaterialMass = false, MassFromLoads = [new CaseFactor(load, 1)] },
        };
        if (seismic)
            m.SeismicCases = [new SeismicCase("Sismo X", new TabulatedSpectrum([0, 4], [Sa, Sa])) { FactorY = 0 }];
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "pilar.reacao");
        ModelFile.Save(m, path);
        return path;
    }

    private static double Period(double inertia) => 2 * Math.PI * Math.Sqrt(Mass * H * H * H / (3 * E * inertia));

    [Fact]
    public void Periodos_e_massas_sao_os_do_oscilador_de_um_grau()
    {
        var report = ModalTools.Modal(Save(seismic: false));

        Assert.Null(report.Aviso);
        Assert.Empty(report.CasosSismicos);
        // Os dois modos de flexão (um por inércia), cada um com toda a massa de uma direção horizontal.
        var flexure = report.Modos.Where(m => m.MassaX + m.MassaY > 0.5).OrderByDescending(m => m.Periodo).ToList();
        Assert.Equal(2, flexure.Count);
        Assert.Equal(Period(Iz), flexure[0].Periodo, 6);
        Assert.Equal(Period(Iy), flexure[1].Periodo, 6);
        Assert.All(flexure, m => Assert.Equal(1, m.MassaX + m.MassaY, 6));
        Assert.Equal(1, report.MassaAcumulada[0], 6);
        Assert.Equal(1, report.MassaAcumulada[1], 6);
    }

    [Fact]
    public void Cortante_na_base_do_caso_sismico_e_massa_vezes_aceleracao()
    {
        var report = ModalTools.Modal(Save(seismic: true));

        var row = Assert.Single(report.CasosSismicos);
        Assert.Equal("Sismo X", row.Caso);
        Assert.Equal(Mass * Sa, row.CortanteX, 6);
        Assert.Equal(0, row.CortanteY, 6);
    }
}
