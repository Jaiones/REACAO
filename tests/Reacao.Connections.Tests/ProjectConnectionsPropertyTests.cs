using System.Collections.Concurrent;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Ligações do projeto em pórticos sorteados (vigas articuladas nas mesas e na alma dos pilares, perfis e esforços
/// diferentes, uma emenda): todo encontro sai ligado ou com o motivo; o que é proposto, padronizado ou refeito passa na
/// verificação com todas as outras gravadas; a padronização não aumenta os detalhes nem passa do peso combinado; o modelo
/// espelhado recebe os mesmos tipos; e, depois de trocar perfis, nenhuma ligação que não passa some de "Refazer pendentes".
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de modelos (o CI usa o padrão).</remarks>
public class ProjectConnectionsPropertyTests(ITestOutputHelper output)
{
    private static readonly int First = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 2;

    private static readonly string[] Beams = ["VS 200 x 19", "VS 300 x 28", "VS 350 x 38", "VS 450 x 51", "VS 500 x 61"];
    private static readonly string[] Columns = ["CS 250 x 52", "CS 300 x 62", "CS 350 x 93"];

    private sealed class Forces(Dictionary<int, (double N, double V)> of, double length) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("C1", true), new DesignCombination("C2", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var (n, v) = of.GetValueOrDefault(memberId);
            var k = combination == "C1" ? 1 : -0.4;
            return [new(0, k * n, 0, k * v, 0, 0, 0), new(length, k * n, 0, -k * v, 0, 0, 0)];
        }
    }

    private static Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };

    /// <summary>Quadro de um pavimento com vãos sorteados; <paramref name="swap"/> troca o perfil de algumas vigas.</summary>
    private static (StructuralModel Model, Forces Forces, string Text) Frame(int seed, bool mirror = false, bool swap = false)
    {
        var r = new Random(seed);
        var model = new StructuralModel();
        var steel = (r.Next(2) == 0 ? SteelGrades.MR250 : SteelGrades.AR350).ToCoreMaterial();
        var (nx, ny, id) = (r.Next(2, 4), r.Next(1, 4), 0);
        var forces = new Dictionary<int, (double, double)>();
        var tops = new Node[nx, ny];
        var column = P(Columns[r.Next(Columns.Length)]);
        for (var i = 0; i < nx; i++)
            for (var j = 0; j < ny; j++)
            {
                tops[i, j] = model.AddNode(100 + 10 * i + j, (mirror ? -1 : 1) * 6 * i, 5 * j, 3);
                var foot = model.AddNode(200 + 10 * i + j, tops[i, j].X, 5 * j, 0);
                model.AddSupport(new Support(foot, [true, true, true, false, false, true]));
                model.AddMember(new Member(++id, foot, tops[i, j], column, steel) { ConnectionAtStart = EndConnection.Pinned });
                forces[id] = (-100 - 400 * r.NextDouble(), 5);
            }

        // Um terço das vigas com o mesmo perfil e esforços diferentes, para a padronização ter o que juntar.
        var common = Beams[r.Next(Beams.Length)];
        void Beam(Node a, Node b)
        {
            var name = r.Next(3) == 0 ? Beams[r.Next(Beams.Length)] : common;
            var other = Beams[r.Next(Beams.Length)];
            var (n, v) = (r.Next(3) == 0 ? 60 * r.NextDouble() - 30 : 0, 15 + r.NextDouble() * 1e3 * 0.12);
            if (swap && r.Next(2) == 0)
                name = other;
            model.AddMember(new Member(++id, a, b, P(name), steel) { ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
            forces[id] = (n, v);
        }

        for (var i = 0; i < nx; i++)
            for (var j = 0; j < ny; j++)
            {
                if (i + 1 < nx)
                    Beam(tops[i, j], tops[i + 1, j]);
                if (j + 1 < ny)
                    Beam(tops[i, j], tops[i, j + 1]);
            }

        return (model, new Forces(forces, 6), $"{nx} × {ny} pilares {column.Name}, {model.Members.Count - nx * ny} vigas, {steel.Name}");
    }

    private static bool Passes(ConnectionCheckResult r) => r is { Problem: null, Trail.Verdict.Ok: true };

    private static IEnumerable<string> Problems(int seed)
    {
        var (model, forces, _) = Frame(seed);
        var p = ConnectionChoices.Propose(model, forces, cancel: TestContext.Current.CancellationToken);
        foreach (var e in Failing(model, forces, p.Connections, "proposta"))
            yield return e;
        foreach (var m in model.Members.Where(m => m.Start.Z == m.End.Z))
            foreach (var end in new[] { m.Start.Id, m.End.Id })
                if (p.Connections.Count(c => c.Node == end && c.SupportedMember == m.Id) + p.Unresolved.Count(u => u.Node == end && u.Member == m.Id) != 1)
                    yield return $"viga {m.Id} no nó {end}: sem ligação nem motivo, ou repetida";

        var std = ConnectionChoices.Standardize(model, forces, p, 0.10, TestContext.Current.CancellationToken);
        foreach (var e in Failing(model, forces, std.Connections, "padronizada"))
            yield return e;
        if (!std.Connections.Select(c => (c.Id, c.Node, c.SupportedMember)).SequenceEqual(p.Connections.Select(c => (c.Id, c.Node, c.SupportedMember))))
            yield return "a padronização trocou números ou encontros";
        int Details(ConnectionProposal x) => x.Connections.Select(ConnectionChoices.Detail).Where(d => d is not null).Distinct().Count();
        double Mass(ConnectionProposal x) => x.Connections.Where(c => ConnectionChoices.Detail(c) is not null).Sum(c => ConnectionQuantities.Of(model.WithConnections([c])).SteelMass);
        if (Details(std) > Details(p) || Mass(std) > 1.10 * Mass(p) + 1e-6)
            yield return $"padronização: {Details(p)} detalhes e {Mass(p):0.00} kg viraram {Details(std)} e {Mass(std):0.00} kg";

        var (flipped, flippedForces, _) = Frame(seed, mirror: true);
        var q = ConnectionChoices.Propose(flipped, flippedForces, cancel: TestContext.Current.CancellationToken);
        string Kinds(ConnectionProposal x) => string.Join("; ", x.Connections.OrderBy(c => c.Node).ThenBy(c => c.SupportedMember)
            .Select(c => $"{c.Node}/{c.SupportedMember} {c.GetType().Name} {(c as GenericConnection)?.Template} {ConnectionChoices.Detail(c)}"));
        if (Kinds(p) != Kinds(q))
            yield return $"espelhado muda os tipos: {Kinds(p).Split("; ").Except(Kinds(q).Split("; ")).FirstOrDefault()} | {Kinds(q).Split("; ").Except(Kinds(p).Split("; ")).FirstOrDefault()}";

        // Perfis trocados depois de gravar: o que não passa é refeito ou aparece com o motivo.
        var (swapped, swappedForces, _) = Frame(seed, swap: true);
        var saved = swapped.WithConnections(std.Connections);
        var pending = ConnectionChecks.Run(saved, swappedForces).Where(r => !Passes(r)).Select(r => r.Connection).ToList();
        var redo = ConnectionChoices.Redo(saved, swappedForces, cancel: TestContext.Current.CancellationToken);
        foreach (var c in pending.Where(c => redo.Connections.Count(x => x.Id == c.Id && x.Node == c.Node && x.SupportedMember == c.SupportedMember)
            + redo.Unresolved.Count(u => u.Node == c.Node && u.Member == c.SupportedMember) != 1))
            yield return $"refazer: a ligação {c.Id} ({c.GetType().Name}, nó {c.Node}) não passa e não foi refeita nem apontada";
        var ids = redo.Connections.Select(c => c.Id).ToHashSet();
        var lost = redo.Unresolved.Select(u => (u.Node, u.Member)).ToHashSet();
        foreach (var e in Failing(swapped, swappedForces, [.. std.Connections.Where(c => !ids.Contains(c.Id) && !lost.Contains((c.Node, c.SupportedMember))), .. redo.Connections], "refeita"))
            yield return e;
    }

    private static IEnumerable<string> Failing(StructuralModel model, Forces forces, IReadOnlyList<SteelConnection> list, string what) =>
        ConnectionChecks.Run(model.WithConnections(list), forces).Where(r => !Passes(r))
            .Select(r => $"{what} não passa: {r.Connection.GetType().Name} no nó {r.Connection.Node}, barra {r.Connection.SupportedMember}: {r.Problem ?? $"{r.Trail?.Verdict?.Utilization:0.000}"}");

    [Fact]
    public void Ligacoes_do_projeto_sorteado()
    {
        var failures = new ConcurrentBag<string>();
        for (var seed = First; seed < First + Seeds; seed++)
        {
            var text = Frame(seed).Text;
            try
            {
                foreach (var e in Problems(seed).Take(6))
                    failures.Add($"semente {seed} ({text}): {e}");
            }
            catch (Exception e)
            {
                failures.Add($"semente {seed} ({text}): {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reacao."))?.Trim()}");
            }
        }

        foreach (var f in failures.Order())
            output.WriteLine(f);
        Assert.True(failures.IsEmpty, string.Join("\n", failures.Order().Take(60)));
    }
}
