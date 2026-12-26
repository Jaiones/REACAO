using System.Collections.Immutable;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Sequências sorteadas de edições de todo tipo (desenho, cópias, pavimentos, propriedades, cargas, lajes, fundações,
/// grupos, camadas...): depois de cada passo o arquivo grava e abre igual, e N passos com N voltas devolvem o mesmo arquivo.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos e REACAO_PRIMEIRA escolhe a primeira semente.</remarks>
public sealed class EditSequencePropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 6;
    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    [Fact]
    public void N_passos_e_N_voltas()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            foreach (var e in Run(seed).Take(3))
                failures.Add($"semente {seed}: {e}");
        });
        foreach (var f in failures.Order())
            output.WriteLine(f);
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Order().Take(60)));
    }

    private static string Json(ModelDocument d) => ModelFile.ToJson(ModelBridge.ToModel(d));

    private static List<string> Run(int seed)
    {
        var bad = new List<string>();
        var r = new Random(seed + 7000);
        var history = new DocumentHistory(TransformPropertyTests.Loaded(seed).Doc);
        var states = new List<(string Step, string Json)> { ("início", Json(history.Current)) };
        for (var i = 0; i < 25; i++)
        {
            var before = history.Current;
            var name = "?";
            try
            {
                EditCommand? edit;
                (name, edit) = Edit(before, r);
                if (edit is null || !history.Execute(edit))
                    continue;
                var json = Json(history.Current);
                states.Add((name, json));
                if (ModelFile.ToJson(ModelFile.FromJson(json)) != json)
                    bad.Add($"depois de {name}, o arquivo aberto e gravado de novo é outro");
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException && ReferenceEquals(history.Current, before) && e.StackTrace?.Contains("ModelBridge") != true)
            {
                // Edição recusada com mensagem: o documento não mudou.
            }
            catch (Exception e)
            {
                return [.. bad, $"{name} depois de {string.Join(", ", states.TakeLast(5).Select(s => s.Step))}: {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reacao."))?.Trim()}"];
            }
        }

        for (var i = states.Count - 2; i >= 0; i--)
        {
            history.Undo();
            if (Json(history.Current) != states[i].Json)
                bad.Add($"desfazer {states[i + 1].Step} não volta ao que era");
        }

        if (history.CanUndo)
            bad.Add("sobrou passo para desfazer");
        for (var i = 1; i < states.Count; i++)
        {
            history.Redo();
            if (Json(history.Current) != states[i].Json)
                bad.Add($"refazer {states[i].Step} dá outro modelo");
        }

        return bad;
    }

    internal static (string Name, EditCommand? Edit) Edit(ModelDocument d, Random r)
    {
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        T? Pick<T>(IEnumerable<T> all) => all.ToList() is { Count: > 0 } l ? l[r.Next(l.Count)] : default;
        List<int> Some(IEnumerable<int> all, int oneIn) => all.Where(_ => r.Next(oneIn) == 0).ToList();
        var members = Some(d.Members.Keys, 6);
        var nodes = members.SelectMany(id => new[] { d.Members[id].Start.Id, d.Members[id].End.Id }).Distinct().ToList();
        var set = SelectionSet.Of(nodes: nodes, members: members, panels: Some(d.LoadPanels.Keys, 4), plates: Some(d.Plates.Keys, 2));
        var key = Pick(d.LoadCases)?.Key ?? 0;
        var stories = DrawEdits.Stories(d);
        var top = d.Nodes.Count == 0 ? 0 : d.Nodes.Values.Max(n => n.Z);
        if (d.Members.Count == 0)
            return ("nada", null);
        var one = Pick(d.Members.Values)!;
        var plate = Pick(d.Plates.Values);
        var base0 = Pick(d.Supports.Keys);
        List<Vec3> Rect(double x, double y, double z, double a, double b) => r.Next(2) == 0
            ? [new(x, y, z), new(x + a, y, z), new(x + a, y + b, z), new(x, y + b, z)] : [new(x, y, z), new(x, y + b, z), new(x + a, y + b, z), new(x + a, y, z)];
        return r.Next(34) switch
        {
            0 => ("espelhar", DrawEdits.Mirror(set, new Vec3(-50, 0, 0), new Vec3(0, 1, 0))),
            1 => ("girar", DrawEdits.PolarArray(set, new Vec3(-50, 0, 0), new Vec3(0, 0, 1), U(0.3, 3), 1)),
            2 => ("mover", DrawEdits.Move(set, new Vec3(U(-1, 1), 0, 0))),
            3 => ("copiar", DrawEdits.Array(set, new Vec3(0, 200, 0), 2)),
            4 => ("apagar", ModelEdits.DeleteSelection(set)),
            5 => ("mover nós", ModelEdits.MoveNodes(set.Nodes, 0, 0, U(-0.05, 0.05))),
            6 => ("apagar barras", ModelEdits.DeleteMembers(Some(d.Members.Keys, 12))),
            7 => ("apagar nós", ModelEdits.DeleteNodes(Some(d.Nodes.Keys, 20))),
            8 when stories.Count > 1 => ("copiar pavimento", DrawEdits.CopyStory(stories[0], [stories[^1]], false)),
            9 when stories.Count > 1 => ("propagar pavimento", DrawEdits.CopyStory(stories[r.Next(stories.Count)], [stories[r.Next(stories.Count)]], true)),
            10 => ("pavimento novo", stories.Count == 0 ? null : DrawEdits.CopyStory(stories[^1], [new Story("cobertura", top + 3, top)], false)),
            11 => ("nova barra", DrawEdits.AddMember(new(one.Start.X, one.Start.Y, one.Start.Z), new(U(-5, 5), U(-5, 5), top + 1), one.Section, one.Material)),
            12 => ("apoio", DrawEdits.SetSupportsCustom(nodes, [r.Next(2) == 0, true, true, false, false, false], [U(1, 1e4), 0, 0, 0, 0, 50])),
            13 => ("tirar apoio", DrawEdits.SetSupports(Some(d.Supports.Keys, 5), SupportType.None)),
            14 => ("carga nodal", DrawEdits.AddNodalLoads(key, nodes, U(-1, 1), 0, U(-1, 1))),
            15 => ("carga na barra", DrawEdits.AddMemberLoads(key, members, LoadDirection.GlobalZ, U(-2, 0))),
            16 => ("apagar cargas", LoadEdits.DeleteOn(set, r.Next(2) == 0 ? key : null)),
            17 => ("copiar cargas", LoadEdits.CopyTo(key, Pick(d.LoadCases)?.Key ?? 0, set)),
            18 => ("duplicar caso", LoadEdits.Duplicate(key, "cópia " + r.Next(1000))),
            19 => ("apagar caso", PropertyEdits.DeleteLoadCase(key)),
            20 => ("seção e giro", PropertyEdits.SetMembers(members, new MemberChanges { Section = one.Section, RollAngle = U(0, 3) })),
            21 => ("extremidade", PropertyEdits.SetMembers(members, new MemberChanges { ConnectionAtStart = EndConnection.Rigid with { My = U(10, 1e4) } })),
            22 => ("laje", PlateEdits.AddPlate(Rect(U(-3, 3), U(-3, 3), Pick(stories)?.Elevation ?? 0, U(2, 5), U(2, 5)), new PlateSpec(0.12, C30, 1), null)),
            23 when plate is not null => ("abertura", PlateEdits.AddOpening(Rect(plate.Outline.Average(p => p.X) - 0.3, plate.Outline.Average(p => p.Y) - 0.3, plate.Outline[0].Z, 0.6, 0.5))),
            24 when plate is not null => ("carga na laje", PlateEdits.AddPlatePressure(plate.Id, key, U(-3, 0), r.Next(2) == 0 ? ShellLoadDirection.LocalZ : ShellLoadDirection.GlobalZ)),
            25 when plate is not null => ("malha da laje", ReinforcementEdits.SetSlab(new SlabReinforcement(plate.Id) { BottomX = new(0.008, 0.15), TopY = new(0.01, 0.12) })),
            26 when plate is not null => ("apagar laje", PlateEdits.DeletePlates([plate.Id])),
            27 => ("armadura", ReinforcementEdits.Set(new MemberReinforcement(one.Id) { Bottom = new BarSet(3, 0.0125) })),
            28 when d.Supports.Count > 0 => ("sapata", FoundationEdits.Set(new Foundation(FoundationEdits.NextId(d), FoundationKind.Footing, [new(base0, 0.3, 0.2)], 1.5, 1.2, 0.5, 0.05, 25) { SoilPressure = 200 })),
            29 => ("camada", r.Next(3) == 0 && d.Layers.Count > 0 ? LayerEdits.Delete(Pick(d.Layers)!.Name) : LayerEdits.Assign(set, d.Layers.Count > 0 ? Pick(d.Layers)!.Name : null)),
            30 => ("nova camada", LayerEdits.Add("camada " + r.Next(1000))),
            31 => ("grupo", members.Count < 2 ? null : MemberGroupEdits.Create("grupo " + r.Next(1000), members)),
            32 => ("peça", PieceEdits.Check(d, [.. d.Members.Values.Where(m => m.Id == one.Id || m.Start.Id == one.End.Id).Take(2).Select(m => m.Id)]).Members is { Count: > 1 } chain
                ? PieceEdits.Create(PieceEdits.NextName(d), chain) : null),
            33 when d.Supports.Count > 3 => ("estacas", PileGroupEdits.Set(new PileGroup(PileGroupEdits.NextId(d), d.Supports.Keys.OrderBy(_ => r.Next()).Take(3).ToList(), 0.3, 10, 0.5), 1e5, 1e4)),
            _ => ("apagar combinação", PropertyEdits.DeleteCombinations(d.Combinations.Count > 1 ? [0] : [])),
        };
    }
}
