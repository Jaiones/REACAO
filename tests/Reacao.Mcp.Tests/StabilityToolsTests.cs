using Reacao.Codes.Stability;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Estabilidade global para o assistente (roteiro 4.4d). Dois pilares engastados de 3 m ligados no topo por uma viga
/// rotulada nas duas pontas: cada pilar é um balanço de rigidez k = 3·EI/h³ (flecha do balanço com carga na ponta,
/// Martha, Análise de Estruturas, 2. ed., 2017, cap. 3). A viga leva F = H/(2 + k·L/EA) ao pilar de longe, e o pilar
/// carregado anda u = (H − F)/k e o outro F/k; sem laje nem diafragma o γz usa o pilar que mais anda e o B2 a média dos
/// topos do pórtico, H/(2k). A ferramenta, que passa pelo solver, tem de dar o γz, o α e o B2 da norma com esses
/// deslocamentos escritos à mão.
/// </summary>
public sealed class StabilityToolsTests
{
    private const double H = 3, Fh = 10, P = 500, E = 25e6, B = 0.4;
    private static readonly double Inertia = Math.Pow(B, 4) / 12;

    private static StructuralModel Frame(double fh = Fh)
    {
        var section = new Section("40x40", B * B, Inertia, Inertia, 0.141 * Math.Pow(B, 4));
        var material = new Material("C25", E, ShearModulus: E / 2.4);
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 5, 0, 0);
        m.AddNode(3, 0, 0, H);
        m.AddNode(4, 5, 0, H);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), section, material));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), section, material));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), section, material)
        {
            ConnectionAtStart = EndConnection.Pinned,
            ConnectionAtEnd = EndConnection.Pinned,
        });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        var load = new LoadCase("Q");
        load.Add(new NodalLoad(m.GetNode(3), Fx: fh, Fz: -P));
        load.Add(new NodalLoad(m.GetNode(4), Fz: -P));
        m.AddLoadCase(load);
        m.AddCombination("ELU", (load, 1.0));
        return m;
    }

    private static string Save(StructuralModel m)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-mcp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "portico.reacao");
        ModelFile.Save(m, path);
        return path;
    }

    [Fact]
    public void GammaZ_alfa_e_B2_sao_os_da_norma_com_o_deslocamento_da_solucao_fechada()
    {
        var report = StabilityTools.Stability(Save(Frame()));

        // Só X tem força horizontal; Y fica de fora.
        var row = Assert.Single(report.Linhas);
        Assert.Equal(("ELU", "X", 1), (row.Combinacao, row.Direcao, row.Pavimentos));
        Assert.Empty(row.Notas);
        Assert.Null(report.Imperfeicao);

        var k = 3 * E * Inertia / Math.Pow(H, 3);
        var u = (Fh - Fh / (2 + k * 5 / (E * B * B))) / k;
        var gz = GlobalStability.GammaZ([new StoreyData(H, 2 * P, Fh, u)]);
        var alpha = GlobalStability.Alpha(H, 2 * P, GlobalStability.EquivalentStiffness(Fh, H, u), 1);
        var sway = GlobalStability.Sway([new StoreyDrift(H, Fh / (2 * k), 2 * P, Fh, 2 * P)]);
        Assert.Equal(gz.GammaZ, row.GammaZ!.Value, 4);
        Assert.Equal("nós fixos", row.ClasseGammaZ);
        Assert.Equal(alpha.Alpha, row.Alfa!.Value, 4);
        Assert.Equal(alpha.Limit, row.LimiteAlfa!.Value, 6);
        Assert.Equal(sway.B2.Max(), row.B2!.Value, 4);
        Assert.Contains("Coeficiente γz", row.Trilha);
    }

    [Fact]
    public void Sem_forca_horizontal_avisa_e_nao_da_numero()
    {
        var report = StabilityTools.Stability(Save(Frame(fh: 0)));

        Assert.Empty(report.Linhas);
        Assert.NotNull(report.Aviso);
    }

    [Fact]
    public void Imperfeicao_gravada_no_modelo_entra_no_calculo_e_no_relatorio()
    {
        var m = Frame();
        m.Analysis = m.Analysis with { Imperfection = new SwayImperfection(1, 0) };

        var report = StabilityTools.Stability(Save(m));

        Assert.Equal("desaprumo h/333 na direção (1; 0)", report.Imperfeicao);
        // O desaprumo aumenta o deslocamento do topo, e com ele o γz.
        Assert.True(report.Linhas.Single().GammaZ > StabilityTools.Stability(Save(Frame())).Linhas.Single().GammaZ);
    }
}
