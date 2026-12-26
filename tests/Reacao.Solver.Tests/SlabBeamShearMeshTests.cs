using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Laje de 12 x 12 m e 10 cm sobre vigas 20 x 60 a cada 6 m e nove pilares 30 x 30: a cortante e o momento da viga
/// interna que chega ao pilar de borda não podem depender do passo da malha da laje. Referência: a mesma estrutura
/// com malha uniforme de 0,125 m feita à mão (cortante 27,65 kN no pilar de borda e 31,87 kN no central; momento
/// −44,73 kN·m no pilar central), que converge como h² (0,25 m: 26,79 / 31,61 / −44,64). Sem as linhas em volta dos
/// pilares, a malha de 1 m dava 15,7 / 20,8 / −38,6 (−43% na cortante), a de 0,5 m 24,2 / 29,9 / −44,0 e a de 2 m
/// 3,7 / 5,6 / −19,1. Com elas, a cortante fica a menos de 5% em todas.
/// </summary>
public class SlabBeamShearMeshTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(2.0)]
    [InlineData(1.0)]
    [InlineData(0.5)]
    [InlineData(0.25)]
    public void Viga_sob_laje_fecha_a_cortante_em_qualquer_malha(double mesh)
    {
        var c = new Material("C30", 26072e3, 0, 26072e3 / 2.4);
        var beam = new Section("V", 0.12, 0.2 * 0.216 / 12, 0.6 * 0.008 / 12, 1e-9);
        var column = new Section("P", 0.09, 0.09 * 0.09 / 12, 0.09 * 0.09 / 12, 0.2 * 0.09 * 0.09);
        var model = new StructuralModel();
        var top = new Dictionary<(int, int), Node>();
        var ids = 0;
        foreach (var x in new[] { 0, 6, 12 })
            foreach (var y in new[] { 0, 6, 12 })
            {
                var foot = model.AddNode(++ids, x, y, 0);
                top[(x, y)] = model.AddNode(++ids, x, y, 3);
                model.AddSupport(Support.Fixed(foot));
                model.AddMember(new Member(model.Members.Count + 1, foot, top[(x, y)], column, c));
            }

        Member? probe = null, probe2 = null;
        foreach (var line in new[] { 0, 6, 12 })
            foreach (var k in new[] { 0, 6 })
            {
                var a = model.AddMember(new Member(model.Members.Count + 1, top[(k, line)], top[(k + 6, line)], beam, c));
                model.AddMember(new Member(model.Members.Count + 1, top[(line, k)], top[(line, k + 6)], beam, c));
                if (line == 6 && k == 0) probe = a;
                if (line == 6 && k == 6) probe2 = a;
            }

        model.SetPlate(new Plate(1, new[] { new Vector3(0, 0, 3), new Vector3(12, 0, 3), new Vector3(12, 12, 3), new Vector3(0, 12, 3) }, 0.10, c, mesh));
        model.AddLoadCase(new LoadCase("PP").Add(new PlatePressure(1, -2.5, ShellLoadDirection.GlobalZ)));

        var analysis = AnalysisModel.Build(model);
        var result = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        var pieces = analysis.MemberPieces[probe!.Id].OrderBy(p => p.Start).ToList();
        var first = result.MemberEnd(pieces[0].MemberId);
        var last = result.MemberEnd(pieces[^1].MemberId);
        output.WriteLine($"malha {mesh}: {analysis.Model.Shells.Count} cascas, V(0) {first.FzI:F2}, V(6) {last.FzJ:F2}, M(6) {last.MyJ:F2}");

        Assert.Equal(27.65, Math.Abs(first.FzI), 27.65 * 0.05);
        Assert.Equal(31.87, Math.Abs(last.FzJ), 31.87 * 0.05);
        // O momento no apoio converge mais devagar: com 3 elementos por vão (2 m) fica 7% abaixo.
        Assert.Equal(44.73, Math.Abs(last.MyJ), 44.73 * (mesh > 1 ? 0.08 : 0.03));
        Assert.Equal(2.5 * 144, analysis.Model.Supports.Sum(s => result.Reaction(s.Node.Id).Fz), 1e-6);
    }
}
