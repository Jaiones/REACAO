using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Salvar, fechar e abrir no meio de uma sequência sorteada de edições: o modelo aberto dá o mesmo cálculo, as mesmas
/// mensagens e o mesmo memorial (cargas, verificações, lajes, fundações) que o modelo da tela, que não passou pelo arquivo.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos e REACAO_PRIMEIRA escolhe a primeira semente.</remarks>
public sealed class SaveMidEditPropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 2;

    [Fact]
    public void Aberto_no_meio_da_edicao_calcula_igual()
    {
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(First, First + Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, seed =>
        {
            foreach (var e in Run(seed).Take(6))
                failures.Add($"semente {seed}: {e}");
        });
        foreach (var f in failures.Order())
            output.WriteLine(f);
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Order().Take(60)));
    }

    /// <summary>
    /// Viga de 6 m esticada para 8 m pelo nó: a carga lançada depois no meio do vão fica a 4 m (ficava a 3 m, com o
    /// comprimento de antes), e o que a tela guarda da barra, do apoio e da casca é a posição nova.
    /// </summary>
    [Fact]
    public void Carga_no_meio_do_vao_depois_de_mover_o_no()
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0));
        model.AddMember(new Member(1, a, b, new Section("S", 0.01, 1e-4, 1e-4, 1e-4), new Material("M", 2e8, 78.5, 8e7)));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Pinned(b));
        model.AddLoadCase(new LoadCase("Q"));
        var history = new DocumentHistory(ModelBridge.FromModel(model));
        history.Execute(ModelEdits.MoveNodes([2], 2, 0, 0));
        var spec = new MemberLoadSpec { Type = MemberLoadType.Point, Value = 10, Start = 0.5 };
        history.Execute(DrawEdits.AddMemberLoads(history.Current.LoadCases[0].Key, [1], spec));
        Assert.Equal(4, Assert.IsType<MemberPointLoad>(history.Current.LoadCases[0].Loads.Single()).Position, 9);
        Assert.Equal(8, history.Current.Members[1].Length, 9);
        Assert.Equal(8, history.Current.Supports[2].Node.X, 9);
    }

    private static List<string> Run(int seed)
    {
        var bad = new List<string>();
        var r = new Random(seed + 9000);
        var history = new DocumentHistory(TransformPropertyTests.Loaded(seed).Doc);
        var steps = new List<string>();
        for (var i = 1; i <= 16; i++)
        {
            try
            {
                var (name, edit) = r.Next(3) == 0 ? Settings(history.Current, r) : EditSequencePropertyTests.Edit(history.Current, r);
                if (edit is not null && history.Execute(edit))
                    steps.Add(name);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                // Edição recusada: o documento não mudou.
            }

            if (i % 8 != 0)
                continue;
            // Edição que deixou o modelo sem cálculo (mecanismo, apoio apagado): volta até calcular.
            while (AnalysisRunner.Run(history.Current, 1).HasErrors && history.Undo())
                steps.Add("desfazer");
            var live = history.Current;
            var opened = ModelBridge.FromModel(ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(live))));
            var (a, b) = (Lines(live), Lines(opened));
            var where = $"depois de {string.Join(", ", steps.TakeLast(8))}";
            foreach (var (x, y) in a.Zip(b).Where(p => p.First != p.Second).Take(3))
                bad.Add($"{where}\n   na tela: {x}\n   aberto:  {y}");
            if (a.Count != b.Count)
                bad.Add($"{where}: {a.Count} linhas na tela e {b.Count} no arquivo aberto");
        }

        return bad;
    }

    /// <summary>Critérios, opções de análise, combinações e vento, que o sorteio das edições não mexe.</summary>
    private static (string, EditCommand?) Settings(ModelDocument d, Random r)
    {
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        var some = d.Members.Keys.Where(_ => r.Next(4) == 0).ToList();
        var plate = d.Plates.Values.FirstOrDefault();
        return r.Next(10) switch
        {
            0 => ("critérios por função", CriterionEdits.LinkByRole(some, [MaterialKind.Steel, MaterialKind.CastInPlaceConcrete])),
            1 => ("vento", WindEdits.Set(new WindSettings { V0 = U(30, 45), Cpi = [-0.3, 0.2], Panels = WindEdits.EnvelopePanels(d) })),
            2 when d.Wind is not null => ("casos de vento", WindEdits.ApplyGenerated(d.Wind, [.. Reacao.Codes.Wind.WindCaseGenerator.Generate(ModelBridge.ToModel(d)).Cases.Select(c => c.Case)])),
            3 => ("combinações da norma", CombinationEdits.Nbr8681(d) is { Failed: false } c ? PropertyEdits.ReplaceGenerated(c.Entries) : null),
            4 => ("divisões", CriteriaEdits.SetMemberDivisions(r.Next(1, 4))),
            5 => ("travamentos", PropertyEdits.SetMembers(some, new MemberChanges { RollAngle = U(0, 1) })),
            6 => ("liberação", ReleaseEdits.Set(some, [null, null, null, null, U(10, 1e4), 0], [null, null, null, null, null, null])),
            7 => ("caso novo", PropertyEdits.AddLoadCase("SC " + r.Next(1000), LoadNature.Variable)),
            8 when plate is not null => ("cabos", TendonEdits.Set(plate.Id, [])),
            _ => ("P-Delta", CriteriaEdits.SetPDelta(r.Next(2) == 0, 1e-4, 20)),
        };
    }

    private static List<string> Lines(ModelDocument d)
    {
        var set = AnalysisRunner.Run(d, 1);
        var lines = set.Messages.Select(m => $"{m.Severity} {m.Code}: {m.Text} {string.Join(" ", m.Entities)}").ToList();
        if (!set.HasResults)
            return lines;
        foreach (var s in set.States.Where(s => s.State is not null))
            foreach (var m in d.Members.Values)
            {
                var (at, x) = s.Locate(m.Id, 0.4 * m.Length);
                var f = s.State!.InternalForcesAt(at, x);
                var u = s.State.Displacement(m.End.Id);
                lines.Add(FormattableString.Invariant($"{s.Name} barra {m.Id}: N {f.N:g6} Vy {f.Vy:g6} Vz {f.Vz:g6} T {f.T:g6} My {f.My:g6} Mz {f.Mz:g6}; nó {m.End.Id}: {u.Ux:g6} {u.Uy:g6} {u.Uz:g6}"));
            }

        lines.AddRange(ProjectMemorial.Build(ModelBridge.ToModel(d), set, ApostilaLevel.Technical).ToHtml().Split('\n'));
        return lines;
    }
}
