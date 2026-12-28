using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>Formato 60 (ADR 0282): carga em linha na placa, a parede sobre a laje sem viga.</summary>
public class Format60Tests
{
    private static readonly Material Concrete = new("C30", 30e6, 25, 12.5e6) { Kind = MaterialKind.CastInPlaceConcrete };

    private static IReadOnlyList<Vector3> Square(double side) => [new(0, 0, 0), new(side, 0, 0), new(side, side, 0), new(0, side, 0)];

    [Fact]
    public void Plate_line_load_round_trips_and_is_left_out_without_it()
    {
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, Square(4), 0.12, Concrete, 0.5));
        var c = m.AddLoadCase(new LoadCase("Paredes"));
        var without = ModelFile.ToJson(m);
        Assert.DoesNotContain("plateLineLoads", without);
        var old = JsonNode.Parse(without)!.AsObject();
        old["format"] = 59;
        Assert.Empty(ModelFile.FromJson(old.ToJsonString()).LoadCases[0].PlateLineLoads);

        var load = new PlateLineLoad(1, new Vector3(0.63, 1.9, 0), new Vector3(3.17, 1.9, 0), -5.4);
        c.Add(load);
        Assert.Equal(load, Assert.Single(ModelFile.FromJson(ModelFile.ToJson(m)).LoadCases[0].PlateLineLoads));
        Assert.Equal(-10.8, Assert.Single(LoadCase.FromCombination(new LoadCombination("x", [(c, 2.0)])).PlateLineLoads).Value, 9);
    }

    /// <summary>
    /// Placa quadrada simplesmente apoiada com carga em linha fora das linhas da malha. Flecha pela série de Navier para a
    /// força concentrada (Timoshenko e Woinowsky-Krieger, "Theory of Plates and Shells", 2ª ed., art. 34), integrada ao longo
    /// da linha: w = 4/(π⁴·D·a²)·ΣΣ F·sen·sen/(m²/a² + n²/a²)², com F = q·sen(nπy₀/a)·∫sen(mπx/a)dx.
    /// </summary>
    [Fact]
    public void Line_load_off_the_mesh_matches_navier_and_keeps_the_total()
    {
        const double a = 4, h = 0.08, q = 6, y0 = 1.9, x1 = 0.63, x2 = 3.17, mesh = 0.25;
        var model = new StructuralModel();
        var id = 0;
        for (var i = 0; i <= 16; i++)
            for (var j = 0; j <= 16; j++)
            {
                if (i is > 0 and < 16 && j is > 0 and < 16)
                    continue;
                var node = model.AddNode(++id, i * mesh, j * mesh, 0);
                model.AddSupport(new Support(node, [i == 0 && j == 0, (i == 0 && j == 0) || (i == 16 && j == 0), true, false, false, false]));
            }

        model.SetPlate(new Plate(1, Square(a), h, Concrete, mesh));
        model.AddLoadCase(new LoadCase("Paredes")).Add(new PlateLineLoad(1, new Vector3(x1, y0, 0.05), new Vector3(x2, y0, 0.05), -q));
        var built = AnalysisModel.Build(model);
        Assert.Empty(built.LostLoads);
        Assert.Empty(built.Model.LoadCases[0].PlateLineLoads); // já repartida: o efeito construtivo recusa a que sobrar
        var result = LinearStaticAnalysis.Run(built.Model, built.Model.LoadCases[0]);
        Assert.Equal(q * (x2 - x1), built.Model.Supports.Sum(s => result.Reaction(s.Node.Id).Fz), 6);

        var center = built.Model.Nodes.Single(n => Math.Abs(n.X - 2) < 1e-6 && Math.Abs(n.Y - 2) < 1e-6);
        var d = 30e6 * h * h * h / (12 * (1 - 0.04));
        var w = 0.0;
        for (var m = 1; m < 200; m++)
            for (var n = 1; n < 200; n++)
            {
                var f = q * Math.Sin(n * Math.PI * y0 / a) * a / (m * Math.PI) * (Math.Cos(m * Math.PI * x1 / a) - Math.Cos(m * Math.PI * x2 / a));
                w += f * Math.Sin(m * Math.PI / 2) * Math.Sin(n * Math.PI / 2) / Math.Pow((m * m + n * n) / (a * a), 2);
            }

        w *= 4 / (Math.Pow(Math.PI, 4) * d * a * a);
        Assert.InRange(-result.Displacement(center.Id).Uz / w, 0.98, 1.02);
    }

    /// <summary>O trecho dentro da abertura não some calado: sai em <see cref="AnalysisModel.LostLoads"/>. Metade da linha fica fora.</summary>
    [Fact]
    public void Line_over_an_opening_is_reported_as_lost()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square(4), 0.12, Concrete, 0.5) { Openings = [[new(0, 1, 0), new(2, 1, 0), new(2, 3, 0), new(0, 3, 0)]] });
        model.AddLoadCase(new LoadCase("Paredes")).Add(new PlateLineLoad(1, new Vector3(0, 2, 0), new Vector3(4, 2, 0), -5));
        var built = AnalysisModel.Build(model);
        Assert.Equal(-10, built.Model.LoadCases[0].ShellPointLoads.Sum(l => l.Force.Z), 6);
        Assert.Contains("10 kN", Assert.Single(built.LostLoads));
    }

    /// <summary>Alveolar sem capa: a linha vai inteira para as faixas (sem casca que a receba).</summary>
    [Fact]
    public void Slab_strips_without_topping_take_the_whole_line()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square(4), 0.2, Concrete, 0.5)
        {
            System = new SlabSystem(SlabType.HollowCore) { Product = "painel", Direction = new Vector3(1, 0, 0), InertiaPerMeter = 5e-4, SelfWeight = 2.8, StripWidth = 1.0 },
        });
        model.AddLoadCase(new LoadCase("Paredes")).Add(new PlateLineLoad(1, new Vector3(2, 0.5, 0), new Vector3(2, 3.5, 0), -5));
        var built = AnalysisModel.Build(model);
        Assert.Empty(built.LostLoads);
        Assert.Equal(-15, built.Model.LoadCases[0].PointLoads.Sum(l => l.Value), 6);
    }
}
