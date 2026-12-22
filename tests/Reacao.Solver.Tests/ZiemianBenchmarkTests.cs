using System.Text.Json;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Pórtico de referência Frame 13 de R. D. Ziemian e C. W. Ziemian (Benchmark Frames for Structural Analysis, Mendeley
/// Data v1, doi:10.17632/39sjhchwtx.1, CC BY 4.0; artigo em Data in Brief 39, 2021, 107564): 10 andares de 9'6",
/// 3 vãos de 20', pilares engastados, 70 barras divididas em 4 elementos (280), geometria com desaprumo H/500 para a
/// direita, cargas 1,2D + 1,0L + 0,5Lr + 1,0W já fatoradas nos nós, 0,8E (23 200 ksi). Unidades: kip e polegada.
/// Referências do conjunto de dados (direção RIGHT): LA (1ª ordem), WC (2ª ordem elástica "exata", controle de trabalho
/// no MASTAN2) e αcr = 6,137 (flambagem elástica). O "momento de projeto" é o maior |M| nos nós dos 4 elementos da barra.
/// </summary>
public class ZiemianBenchmarkTests
{
    private readonly ITestOutputHelper _out;

    public ZiemianBenchmarkTests(ITestOutputHelper output) => _out = output;

    private sealed record Frame(StructuralModel Model, LoadCase Load, JsonElement Root);

    private static Frame Load()
    {
        var root = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "Ziemian", "frame13.json"))).RootElement;
        var model = StructuralModel.Plane();
        var steel = new Material("A36 com 0,8E", root.GetProperty("E").GetDouble(), 0, 0);
        var nodes = root.GetProperty("nodes").EnumerateObject()
            .ToDictionary(n => int.Parse(n.Name), n => model.AddPlaneNode(int.Parse(n.Name), n.Value[0].GetDouble(), n.Value[1].GetDouble()));
        var sections = root.GetProperty("sections").EnumerateObject()
            .ToDictionary(s => int.Parse(s.Name), s => Section.Plane("S" + s.Name, s.Value[0].GetDouble(), s.Value[1].GetDouble()));
        var id = 0;
        foreach (var e in root.GetProperty("elements").EnumerateArray())
            model.AddMember(new Member(++id, nodes[e[0].GetInt32()], nodes[e[1].GetInt32()], sections[e[2].GetInt32()], steel));
        foreach (var k in new[] { 1, 2, 3, 4 }) model.AddSupport(Support.Fixed(nodes[k]));
        var load = new LoadCase("1,2D + 1,0L + 0,5Lr + 1,0W");
        foreach (var l in root.GetProperty("loads").EnumerateArray())
            load.Add(new NodalLoad(nodes[l[0].GetInt32()], Fx: l[1].GetDouble(), Fz: l[2].GetDouble()));
        return new Frame(model, load, root);
    }

    // Maior diferença relativa nos deslocamentos laterais dos andares e nos momentos de projeto das 70 barras.
    private (double Drift, double Moment) Compare(Frame f, string key, Func<int, double> ux, Func<int, double> endMoment)
    {
        var drift = f.Root.GetProperty("displacements").EnumerateObject().Where(d => d.Value.GetProperty(key).GetDouble() != 0)
            .Max(d => Math.Abs(ux(int.Parse(d.Name)) / d.Value.GetProperty(key).GetDouble() - 1));
        // Os elementos vêm de 4 em 4 por barra, andar a andar (pilares e depois vigas); nos resultados, as barras 1 a 40
        // são os pilares e 41 a 70 as vigas, na mesma ordem.
        var groups = Enumerable.Range(1, 70).Select(g => Enumerable.Range(4 * g - 3, 4).ToArray()).ToList();
        bool Column(int[] g) { var m = f.Model.FindMember(g[0])!; return Math.Abs(m.EndPoint.X - m.StartPoint.X) < 1; }
        var ordered = groups.Where(Column).Concat(groups.Where(g => !Column(g))).ToList();
        var moment = f.Root.GetProperty("moments").EnumerateObject().Max(m =>
        {
            var k = int.Parse(m.Name);
            var mine = ordered[k - 1].Max(endMoment);
            return Math.Abs(mine - m.Value.GetProperty(key).GetDouble()) / m.Value.GetProperty("MpFy").GetDouble();
        });
        _out.WriteLine($"{key}: deslocamento até {drift:P3}; momento até {moment:P3} de Mp");
        return (drift, moment);
    }

    [Fact]
    public void Frame13_primeira_ordem_igual_ao_LA()
    {
        var f = Load();
        var r = LinearStaticAnalysis.Run(f.Model, f.Load);
        var (drift, moment) = Compare(f, "LA", n => r.Displacement(n).Ux,
            e => Math.Max(Math.Abs(r.InternalForcesAt(e, 0).My), Math.Abs(r.InternalForcesAt(e, f.Model.FindMember(e)!.Length).My)));
        Assert.True(drift < 1e-3);
        Assert.True(moment < 1e-3);
    }

    [Fact]
    public void Frame13_segunda_ordem_perto_do_WC()
    {
        var f = Load();
        var p = PDeltaAnalysis.Run(f.Model, f.Load);
        var pd = Compare(f, "WC", n => p.Displacement(n).Ux,
            e => Math.Max(Math.Abs(p.InternalForcesAt(e, 0).My), Math.Abs(p.InternalForcesAt(e, f.Model.FindMember(e)!.Length).My)));
        var big = LargeDisplacementAnalysis.Run(f.Model, f.Load, steps: 10)[^1];
        var ld = Compare(f, "WC", n => big.Displacements[n].Ux, e => Math.Max(Math.Abs(big.Members[e].MomentStart), Math.Abs(big.Members[e].MomentEnd)));
        // O artigo dá ao método aproximado (SIPC) erros de até 1,4% no deslocamento e 1,6% de Mp no momento.
        Assert.True(pd.Drift < 0.015 && pd.Moment < 0.016);
        Assert.True(ld.Drift < 0.005 && ld.Moment < 0.005);
    }

    [Fact]
    public void Frame13_carga_critica_igual_ao_LBA()
    {
        var f = Load();
        var alpha = BucklingAnalysis.Run(f.Model, f.Load).Modes[0].Factor;
        _out.WriteLine($"αcr = {alpha:F4} (Ziemian: 6,137)");
        Assert.Equal(6.137, alpha, 0.01 * 6.137);
    }
}
