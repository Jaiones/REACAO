using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// P-Delta com uma rigidez geométrica só (<see cref="PDeltaSettings.SingleGeometricStiffness"/>), como o caso de P-Delta
/// do SAP2000/ETABS: a combinação de maior carga vertical dá a rigidez, os casos são resolvidos com ela e somados.
/// </summary>
public sealed class SingleGeometricStiffnessTests
{
    /// <summary>
    /// Pilar em balanço de 4 m (I = 0,9·10⁻⁶ m⁴) com P = 0,8·P_cr e H no topo: δ = H·(tan kL − kL)/(P·k), k = √(P/EI)
    /// (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., art. 1.11). Com a mesma rigidez, a combinação com 2H dá
    /// 2δ, e a com meia carga vertical fica com o δ de P inteiro (acima do dela: a favor da segurança).
    /// </summary>
    [Fact]
    public void Casos_com_a_rigidez_da_combinacao_de_gravidade_se_somam()
    {
        var m = new StructuralModel();
        var bottom = m.AddNode(1, 0, 0, 0);
        var top = m.AddNode(2, 0, 0, 4);
        m.AddMember(new Member(1, bottom, top, new Section("tubo", 1.9e-3, 0.9e-6, 0.9e-6, 1.8e-6), SampleModels.Steel));
        m.AddSupport(Support.Fixed(bottom));
        var ei = 200e6 * 0.9e-6;
        var p = 0.8 * Math.PI * Math.PI * ei / (4 * 16);
        var g = m.AddLoadCase(new LoadCase("G"));
        g.Add(new NodalLoad(top, Fz: -p));
        var h = m.AddLoadCase(new LoadCase("H"));
        h.Add(new NodalLoad(top, Fx: 1));
        m.AddCombination("A", (g, 1.0), (h, 1.0));
        m.AddCombination("B", (g, 1.0), (h, 2.0));
        m.AddCombination("C", (g, 0.5), (h, 1.0));
        var d = ModelBridge.FromModel(m);
        var single = d with { Analysis = d.Analysis with { PDelta = d.Analysis.PDelta with { SingleGeometricStiffness = true } } };

        var each = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken, secondOrder: true);
        var once = AnalysisRunner.Run(single, 1, TestContext.Current.CancellationToken, secondOrder: true);
        Assert.False(once.HasErrors, string.Join("; ", once.Messages.Select(x => x.Text)));
        double Ux(ResultSet set, string name) => set.States.First(s => s.Name == name && s.Kind == ResultKind.Combination).State!.Displacement(2).Ux;

        var k = Math.Sqrt(p / ei);
        var exact = (Math.Tan(4 * k) - 4 * k) / (p * k);
        Assert.Equal(exact, Ux(once, "A"), exact * 0.01);
        Assert.Equal(Ux(each, "A"), Ux(once, "A"), exact * 1e-6);
        Assert.Equal(2 * exact, Ux(once, "B"), exact * 0.02);
        Assert.Equal(exact, Ux(once, "C"), exact * 0.01);
        Assert.True(Ux(once, "C") > 1.5 * Ux(each, "C"), $"{Ux(once, "C")} contra {Ux(each, "C")}");
        Assert.Contains(once.Messages, x => x.Code == "PDELTA_RIGIDEZ_UNICA" && x.Text.Contains("\"A\""));
        Assert.DoesNotContain(once.Messages, x => x.Code == "PDELTA_RIGIDEZ_UNICA_COMPRESSAO");
    }

    /// <summary>
    /// Pórtico de 4 x 4 m, 100 kN no topo de cada pilar e vento de 100 kN: a combinação 1,0 G + 1,4 V comprime o pilar
    /// de sotavento com 100 + 1,4·100·4/4 = 240 kN, mais que os 140 kN da de gravidade 1,4 G usada na rigidez: aviso.
    /// </summary>
    [Fact]
    public void Avisa_quando_o_vento_comprime_mais_que_a_gravidade()
    {
        var m = new StructuralModel();
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 4, 0, 0);
        var c = m.AddNode(3, 0, 0, 4);
        var e = m.AddNode(4, 4, 0, 4);
        var tube = new Section("tubo", 4e-3, 1.3e-5, 1.3e-5, 2.6e-5);
        m.AddMember(new Member(1, a, c, tube, SampleModels.Steel));
        m.AddMember(new Member(2, b, e, tube, SampleModels.Steel));
        m.AddMember(new Member(3, c, e, tube, SampleModels.Steel));
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var g = m.AddLoadCase(new LoadCase("G"));
        g.Add(new NodalLoad(c, Fz: -100));
        g.Add(new NodalLoad(e, Fz: -100));
        var w = m.AddLoadCase(new LoadCase("V"));
        w.Add(new NodalLoad(c, Fx: 100));
        m.AddCombination("G", (g, 1.4));
        m.AddCombination("GV", (g, 1.0), (w, 1.4));
        var d = ModelBridge.FromModel(m);
        d = d with { Analysis = d.Analysis with { PDelta = d.Analysis.PDelta with { SingleGeometricStiffness = true } } };

        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken, secondOrder: true);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(x => x.Text)));
        var warning = Assert.Single(set.Messages, x => x.Code == "PDELTA_RIGIDEZ_UNICA_COMPRESSAO");
        Assert.Contains("\"GV\"", warning.Text);
    }

    [Fact]
    public void Option_goes_to_the_file_only_when_on()
    {
        var off = new StructuralModel { Analysis = new AnalysisSettings { PDelta = new PDeltaSettings { Enabled = true } } };
        Assert.DoesNotContain("singleGeometricStiffness", ModelFile.ToJson(off));
        var on = new StructuralModel { Analysis = new AnalysisSettings { PDelta = new PDeltaSettings { Enabled = true, SingleGeometricStiffness = true } } };
        var json = ModelFile.ToJson(on);
        Assert.Contains("\"singleGeometricStiffness\": true", json);
        Assert.True(ModelFile.FromJson(json, out _).Analysis.PDelta.SingleGeometricStiffness);
    }
}
