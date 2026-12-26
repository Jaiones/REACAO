using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Vento de ponta a ponta nos geradores de treliça (fila do coordenador, 26/12): treliça da galeria, passarela e tesoura
/// treliçada de tubo no galpão. Vento da ABNT NBR 6123:2023 (reticulados planos, 8.3 e 8.4; panos, Tabelas 4 e 5) e, em
/// cada caso, a soma das reações fecha com a soma das cargas (equilíbrio, solução fechada).
/// </summary>
public class GeneratedTrussWindTests(ITestOutputHelper output)
{
    private static Section Find(string n) => ProfileCatalogs.FindAll(n).First(p => p.Designation == n).ToCoreSection();

    private static readonly Func<double, double> Q =
        MemberWindLoads.Pressure(Nbr6123.Edition2023, 35, 1, TerrainCategory.III, BuildingClass.B, 2);

    // Soma das reações de um caso contra a soma das cargas distribuídas nas barras (kN).
    private void Balances(StructuralModel m, LoadCase c)
    {
        m.AddLoadCase(c);
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        Assert.True(set.HasResults);
        var state = set.States.Single(s => s.Name == c.Name).State!;
        var applied = Vector3.Zero;
        foreach (var l in c.UniformLoads)
            applied += l.Direction switch
            {
                LoadDirection.GlobalX => new Vector3(l.Value * l.Member.Length, 0, 0),
                LoadDirection.GlobalY => new Vector3(0, l.Value * l.Member.Length, 0),
                _ => throw new InvalidOperationException(l.Direction.ToString()),
            };
        var r = m.Supports.Select(s => state.Reaction(s.Node.Id)).Aggregate(Vector3.Zero, (sum, x) => sum + new Vector3(x.Fx, x.Fy, x.Fz));
        output.WriteLine($"{c.Name}: carga {applied.X:0.00} {applied.Y:0.00} | reações {r.X:0.00} {r.Y:0.00} {r.Z:0.00}");
        Assert.True(applied.Length > 0.1, "o caso precisa ter carga");
        Assert.Equal(-applied.X, r.X, 1e-3 * applied.Length);
        Assert.Equal(-applied.Y, r.Y, 1e-3 * applied.Length);
        Assert.Equal(0, r.Z, 1e-3 * applied.Length);
    }

    /// <summary>
    /// Treliça da galeria (Pratt de 12 m, 8 painéis, 1,5 m de altura, ao longo de X) com o vento perpendicular ao plano:
    /// um reticulado só, com φ = Ae/A pelo contorno (soma de largura × comprimento das barras sobre 12 × 1,5 m) e a carga
    /// toda nos nós travados fora do plano.
    /// </summary>
    [Fact]
    public void Gallery_truss_takes_the_single_lattice_wind()
    {
        var chord = Find(WalkwayTests.Chord);
        var web = Find(WalkwayTests.Web);
        var d = GeneratorEdits.Truss(new Vec3(0, 0, 0), TrussPattern.Pratt, 12, 8, 1.5, 1.5, false, chord, web,
            SteelGrades.MR250.ToCoreMaterial()).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(d);
        var w = MemberWindLoads.PlaneLattices("V90", m.Members, Nbr6123.Edition2023, Q, 90);
        foreach (var x in w.Warnings) output.WriteLine(x);

        var shadow = m.Members.Sum(b => MemberWindLoads.ShadowWidth(b, new Vector3(0, 1, 0))!.Value * b.Length);
        var phi = shadow / (12 * 1.5);
        Assert.Equal(shadow, w.ShadowArea, 1e-6);
        Assert.Contains(w.Warnings, x => x.StartsWith($"Reticulado 1: φ = {phi:0.###}", StringComparison.Ordinal));
        Assert.DoesNotContain(w.Warnings, x => x.StartsWith("Reticulado 2", StringComparison.Ordinal));
        Balances(m, w.Case);
    }

    /// <summary>
    /// Passarela de WalkwayTests (20 × 2,5 × 2 m) com o vento perpendicular às treliças: dois reticulados iguais, o de
    /// sotavento protegido por η da Figura 14 com o φ do de barlavento e e/hb = 2,5/2. Como os planos são iguais, a força
    /// do segundo é η vezes a do primeiro; transversinas e travessas ficam fora dos planos (ao longo do vento).
    /// </summary>
    [Fact]
    public void Walkway_shields_the_leeward_truss()
    {
        var d = GeneratorEdits.Walkway(new Vec3(0, 0, 0), TrussPattern.Pratt, 20, 8, 2, 2.5, Find(WalkwayTests.Chord), Find(WalkwayTests.Web),
            Find(WalkwayTests.Floor), SteelGrades.MR250.ToCoreMaterial(), 1.0, 5.0).Apply(ModelDocument.Empty());
        var m = ModelBridge.ToModel(d);
        var w = MemberWindLoads.PlaneLattices("V90", m.Members, Nbr6123.Edition2023, Q, 90);
        foreach (var x in w.Warnings) output.WriteLine(x);

        double Plane(double y) => w.Case.UniformLoads
            .Where(l => Math.Abs(l.Member.StartPoint.Y - y) < 1e-6 && Math.Abs(l.Member.EndPoint.Y - y) < 1e-6).Sum(l => l.Value * l.Member.Length);
        var near = m.Members.Where(b => Math.Abs(b.StartPoint.Y) < 1e-6 && Math.Abs(b.EndPoint.Y) < 1e-6).ToList();
        var phi = near.Sum(b => MemberWindLoads.ShadowWidth(b, new Vector3(0, 1, 0))!.Value * b.Length) / (20 * 2);
        var eta = new MemberWind(Nbr6123.Edition2023).Shielding(phi, 2.5 / 2);
        Assert.True(eta < 1);
        Assert.Equal(eta, Plane(2.5) / Plane(0), 1e-6);
        Assert.Contains(w.Warnings, x => x.StartsWith("Reticulado 2:", StringComparison.Ordinal) && x.Contains($"η = {eta:0.###}", StringComparison.Ordinal));
        Balances(m, w.Case);
    }

    /// <summary>
    /// Galpão de 20 × 30 m com tesoura treliçada de tubo (1,2 m no apoio): os panos levam o vento pelas Tabelas 4 e 5,
    /// nenhum fica sem carga e as reações fecham com a resultante dos panos (o atrito de 6.1.5 entra em X ou Y, a 90° e 270°)
    /// em todos os casos. A tesoura fica dentro do
    /// fechamento, sem vento nas barras.
    /// </summary>
    [Fact]
    public void Roof_truss_shed_closes_the_panel_wind()
    {
        var w = SampleModels.Frame().Members.First();
        var shed = GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 8, 4, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true, sagRods: 1, girtSpaces: 3);
        var d = GeneratorEdits.TrussRafters(shed, new Vec3(0, 0, 0), 20, [6, 6, 6, 6, 6], 6, 1.2, TrussPattern.Pratt,
            Find(WalkwayTests.Chord), Find(WalkwayTests.Web), w.Material).Apply(ModelDocument.Empty());
        d = d with { Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] } };
        var m = ModelBridge.ToModel(d);
        var g = WindCaseGenerator.Generate(m);
        foreach (var x in g.Warnings) output.WriteLine(x);
        Assert.NotEmpty(g.Cases);
        foreach (var c in g.Cases)
            m.AddLoadCase(c.Case);
        Assert.Empty(AnalysisRunner.UnloadedWindPanels(m));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        Assert.True(set.HasResults);
        foreach (var c in g.Cases)
        {
            var applied = c.Case.PanelLoads.Aggregate(Vector3.Zero, (sum, l) =>
            {
                var o = m.FindLoadPanel(l.Panel)!.Outline;
                var dir = l.Direction switch { LoadDirection.GlobalX => new Vector3(1, 0, 0), LoadDirection.GlobalY => new Vector3(0, 1, 0), LoadDirection.GlobalZ => new Vector3(0, 0, 1), _ => PlaneGeometry.Normal(o) };
                return sum + dir * (l.Value * PlaneGeometry.Area(o));
            });
            var state = set.States.Single(s => s.Name == c.Case.Name).State!;
            var r = m.Supports.Select(s => state.Reaction(s.Node.Id)).Aggregate(Vector3.Zero, (sum, x) => sum + new Vector3(x.Fx, x.Fy, x.Fz));
            output.WriteLine($"{c.Case.Name}: {applied.X:0.0} {applied.Y:0.0} {applied.Z:0.0} | {r.X:0.0} {r.Y:0.0} {r.Z:0.0}");
            var tol = 1e-3 * Math.Max(1, applied.Length);
            Assert.Equal(-applied.X, r.X, tol);
            Assert.Equal(-applied.Y, r.Y, tol);
            Assert.Equal(-applied.Z, r.Z, tol);
        }
    }
}
