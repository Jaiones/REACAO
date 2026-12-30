using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Empuxo de terra e de água em parede do modelo (formato 62, ADR 0286): p = K·(q + γ·h), com a terra submersa e a água inteira abaixo do
/// lençol (B. M. Das, Fundamentos de Engenharia Geotécnica, empuxo em repouso), e a resultante em conta fechada.
/// </summary>
public class WallPressureTests
{
    // Quatro paredes de 3 m de altura em volta de 6 × 4 m, em pés engastados; a 1 e a 3 na face Y, a 2 e a 4 na face X.
    private static ModelDocument Basement()
    {
        var m = new StructuralModel();
        Vector3[] c = [new(0, 0, -3), new(6, 0, -3), new(6, 4, -3), new(0, 4, -3)];
        for (var i = 0; i < 4; i++)
            m.AddSupport(Support.Fixed(m.AddNode(i + 1, c[i].X, c[i].Y, c[i].Z)));
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (c[i], c[(i + 1) % 4]);
            // A parede 3 é desenhada ao contrário: a normal dela aponta para o outro lado.
            Vector3[] o = [a, b, new(b.X, b.Y, 0), new(a.X, a.Y, 0)];
            m.SetPlate(new Plate(i + 1, i == 2 ? [o[1], o[0], o[3], o[2]] : o, 0.15, SampleModels.Concrete, 0.5) { Kind = PlateKind.Wall });
        }

        return ModelBridge.FromModel(m);
    }

    private static readonly WallPressure Soil = new(0.5, 18, 10, WaterLevel: -2);

    [Fact]
    public void Wall_gets_the_soil_and_water_pressure_pushed_inwards()
    {
        var d = WallPressureEdits.Put([1, 2, 3, 4], "Empuxo", Soil).Apply(Basement());
        var c = d.LoadCases.Single(x => x.Name == "Empuxo");
        Assert.Equal(LoadNature.Permanent, c.Nature);
        // A 3 m: 0,5·(10 + 18·3 − 10·1) + 10·1 = 37 kN/m²; no lençol (2 m): 0,5·(10 + 36) = 23; no topo: 5.
        double At(int plate, double z) => Math.Abs(c.Loads.OfType<PlatePressure>().Where(l => l.Plate == plate).Sum(l => l.At(z)));
        foreach (var id in new[] { 1, 2, 3, 4 })
            Assert.Equal((5.0, 23.0, 37.0), (At(id, 0), At(id, -2), At(id, -3)));
        foreach (var p in d.Plates.Values)
        {
            var push = PlaneGeometry.Normal(p.Outline) * c.Loads.OfType<PlatePressure>().First(l => l.Plate == p.Id).At(-3);
            var center = (p.Outline[0] + p.Outline[2]) * 0.5;
            Assert.True(push.X * (3 - center.X) + push.Y * (2 - center.Y) > 0, $"parede {p.Id} empurrada para fora");
        }

        // De novo, com água por dentro: troca o empuxo, sem somar, e empurra para fora.
        var tank = WallPressureEdits.Put([1], "empuxo", new WallPressure(1, WallPressure.Water, Outward: true)).Apply(d);
        Assert.Equal(d.LoadCases.Count, tank.LoadCases.Count);
        var water = Assert.Single(tank.LoadCases.Single(x => x.Name == "Empuxo").Loads.OfType<PlatePressure>(), l => l.Plate == 1);
        Assert.Equal(-30, water.At(-3) * Math.Sign(c.Loads.OfType<PlatePressure>().First(l => l.Plate == 1).At(-3)), 9);
    }

    [Fact]
    public void Resultant_on_one_wall_matches_the_closed_form()
    {
        var d = WallPressureEdits.Put([1], "Empuxo", Soil).Apply(Basement());
        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        var state = set.States.Single(s => s.Name == "Empuxo").State!;
        // Trapézio de 5 a 23 em 2 m e de 23 a 37 em 1 m: 28 + 30 = 58 kN/m, em 6 m; a malha de 0,5 m passa pelo lençol.
        Assert.Equal(-58.0 * 6, set.Model!.Supports.Sum(s => state.Reaction(s.Node.Id).Fy), 6);
    }

    [Fact]
    public void Level_goes_with_the_wall_and_the_file()
    {
        var d = WallPressureEdits.Put([1, 2, 3, 4], "Empuxo", Soil).Apply(Basement());
        PlatePressure First(ModelDocument x, int plate) => x.LoadCases.Single(c => c.Name == "Empuxo").Loads.OfType<PlatePressure>().First(l => l.Plate == plate);
        var up = DrawEdits.Move(SelectionSet.Of(nodes: [1, 2, 3, 4], plates: [1, 2, 3, 4]), new Vec3(0, 0, 1)).Apply(d);
        Assert.Equal(1, First(up, 1).Surface);
        Assert.Equal(First(d, 1).At(-3), First(up, 1).At(-2));
        var copy = DrawEdits.Copy(SelectionSet.Of(plates: [1]), new Vec3(0, 0, 3)).Apply(d);
        Assert.Equal(3, First(copy, copy.Plates.Keys.Max()).Surface);

        var json = ModelFile.ToJson(ModelBridge.ToModel(d));
        var back = ModelBridge.FromModel(ModelFile.FromJson(json));
        Assert.Equal(d.LoadCases.Single(c => c.Name == "Empuxo").Loads.OfType<PlatePressure>().ToHashSet(), back.LoadCases.Single(c => c.Name == "Empuxo").Loads.OfType<PlatePressure>().ToHashSet());
        // Sem empuxo, o arquivo não ganha campos.
        Assert.DoesNotContain("gradient", ModelFile.ToJson(ModelBridge.ToModel(Basement())));
        Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(System.Text.RegularExpressions.Regex.Replace(json, @",\s*""surface"": -?\d+", "")));
    }

    [Fact]
    public void Assistant_proposal_shows_the_pressure_at_the_foot()
    {
        var d = Basement();
        var op = new WallPressureOp([1, 2], 0.5, 18, 10, Lencol: -2);
        Assert.Contains("37 kN/m² no pé", op.Describe(d)[0].Depois);
        Assert.Equal(4, op.ToEdit(d).Apply(d).LoadCases.Single(c => c.Name == "Empuxo").Loads.Count);
        Assert.Throws<ProposalException>(() => new WallPressureOp([9], 0.5, 18).Describe(d));
        Assert.Throws<ProposalException>(() => new WallPressureOp([1], 0, 18).Describe(d));
    }
}
