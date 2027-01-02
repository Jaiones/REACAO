using Reacao.Codes.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Ligações iguais com uma conta só.</summary>
/// <param name="Governing">A de maior aproveitamento, que leva a conta do grupo.</param>
/// <param name="All">Todas as do grupo, ela inclusive, por número.</param>
public sealed record ConnectionCheckGroup(ConnectionCheckResult Governing, IReadOnlyList<ConnectionCheckResult> All);

/// <summary>
/// Ligações iguais em geometria, perfil e tipo (pedido do João, 29/12/2026). Na geração, o grupo sai com um detalhe só, pela
/// ligação mais solicitada ou pela força mínima (<see cref="MinimumForce"/>). Na verificação, cada ligação segue conferida com
/// os esforços dela, e o grupo mostra a conta da que governa.
/// </summary>
public static class ConnectionGroups
{
    /// <summary>A maior tração e a maior compressão, já com a força mínima, entre as barras iguais (perfil, aço, papel, comprimento e inclinação).</summary>
    internal static Func<Member, (string Combination, double Tension, double Compression)> Axial(StructuralModel model, IDesignForces forces)
    {
        static object Key(Member m) => (m.Section.Name, m.Material.Name, m.Design?.Role, Math.Round(m.Length, 3), Math.Round(Math.Abs(m.EndPoint.Z - m.StartPoint.Z), 3));
        var twins = model.Members.ToLookup(Key);
        var known = new Dictionary<object, (string, double, double)>();
        return m =>
        {
            if (!known.TryGetValue(Key(m), out var force))
            {
                var all = twins[Key(m)].SelectMany(x => new[] { x.Start.Id, x.End.Id }.Select(n => MinimumForce.Axial(model, forces, x, n))).ToList();
                var (tension, compression) = (all.Max(f => f.Tension), all.Max(f => f.Compression));
                // Na força mínima com tração e compressão parecidas, os dois sentidos levam ela: qual deles passa do outro muda com o vento (galpão da v1.0, mão-francesa
                // dimensionada para 45 kN de compressão e 41 de tração reprovava quando a tração passou à frente).
                if (Math.Min(tension, compression) > Math.Max(MinimumForce.Noise, 0.6 * Math.Max(tension, compression)) && MinimumForce.Applies(model, m) && Math.Max(tension, compression) <= MinimumForce.Of(model, forces, m).Value + 1e-9)
                    tension = compression = Math.Max(tension, compression);
                known[Key(m)] = force = (all.MaxBy(f => Math.Max(f.Tension, f.Compression)).Combination, tension, compression);
            }

            return force;
        };
    }

    /// <summary>
    /// Chapa de cisalhamento, cantoneiras, chapa de extremidade, emenda e base entre os mesmos perfis e na mesma face: todas
    /// ficam com o detalhe mais leve que atende a todas, a partir dos que já saíram; na emenda e na base, se nenhum serve
    /// (uma pede chumbador, a outra pede placa), a escada segue do mais pesado. A que não atende nem sozinha fica de fora.
    /// </summary>
    internal static GeneratedConnections Level(StructuralModel model, IDesignForces forces, GeneratedConnections made, IReadOnlySet<int> skip)
    {
        var sections = model.Members.ToDictionary(m => m.Id, m => (m.Section.Name, m.Material.Name));
        object Key(SteelConnection c) => (c.GetType(), c.Face, sections.GetValueOrDefault(c.SupportingMember), sections.GetValueOrDefault(c.SupportedMember));
        // A base leva a folga do dimensionamento também aqui: sem ela, o detalhe comum ficava no limite e passava de 100 % no cálculo seguinte.
        var reserve = new Reserve(forces);
        bool Passes(SteelConnection c) => ConnectionChecks.Alone(model, c, c is ColumnBaseConnection ? reserve : forces) is { Problem: null, Trail.Verdict.Ok: true };
        var leveled = new Dictionary<int, SteelConnection>();
        foreach (var group in made.Connections.Where(c => !skip.Contains(c.Id) && ConnectionChoices.Detail(c) is not null).GroupBy(Key))
        {
            double Mass(SteelConnection c) => ConnectionQuantities.Of(model.WithConnections([c])).SteelMass;
            var details = group.DistinctBy(ConnectionChoices.Detail).OrderBy(Mass).ToList();
            if (details.Count < 2)
            {
                continue;
            }

            // Da mais pesada para a mais leve: um detalhe fraco cai logo na primeira.
            var fit = group.Where(Passes).OrderByDescending(c => details.FindIndex(d => Equals(ConnectionChoices.Detail(d), ConnectionChoices.Detail(c)))).ToList();
            bool Serves(SteelConnection d) => fit.All(c => ConnectionChoices.Transplant(c, d) is { } moved && Passes(moved));
            var one = fit.Count == 0 ? null : details.FirstOrDefault(Serves);
            // Parte do mais pesado entre os que atendem: o de uma base que não passa já vem do fim da escada, e cada volta a
            // aumentaria de novo, até placas de metros e uma malha que não termina.
            for (var (d, round) = (fit.FirstOrDefault(), 0); one is null && round < 4 && d is SpliceConnection or ColumnBaseConnection && fit.Count > 0; round++)
            {
                foreach (var c in fit)
                {
                    d = ConnectionChoices.Transplant(c, d!)! switch
                    {
                        ColumnBaseConnection b => SpliceBaseSizing.Size(model, new Reserve(forces), b),
                        SpliceConnection s => SpliceBaseSizing.Size(model, forces, s),
                        var x => x,
                    };
                    if (!SpliceBaseSizing.Holds(model, forces, d))
                    {
                        d = null; // o último degrau não serve a esta: não há um detalhe só para todas.
                        break;
                    }
                }

                one = d is not null && Serves(d) ? d : null;
            }

            foreach (var c in one is null ? [] : fit)
            {
                leveled[c.Id] = ConnectionChoices.Transplant(c, one!)!;
            }
        }

        if (leveled.Count == 0)
        {
            return made;
        }

        // Os grupos do gerador separam por medida: os que ficaram com o mesmo detalhe viram um.
        var list = made.Connections.Select(c => leveled.GetValueOrDefault(c.Id, c)).ToList();
        var byId = list.ToDictionary(c => c.Id);
        var groups = made.Groups.GroupBy(g => byId[g[0]] is var c && ConnectionChoices.Detail(c) is { } detail && g.Any(leveled.ContainsKey) ? (Key(c), detail) : (object)g[0])
            .Select(g => (IReadOnlyList<int>)[.. g.SelectMany(x => x).Order()]).ToList();
        return new GeneratedConnections(list, groups);
    }

    /// <summary>
    /// Agrupa as verificações das ligações iguais: mesmo tipo, mesmos perfis e aços na mesma ordem, mesma face e as mesmas
    /// medidas de chapas, parafusos e soldas, com o mesmo resultado (atende ou não) e as mesmas pendências. A conta mostrada é a
    /// de maior aproveitamento. A ligação que não pôde ser verificada fica sozinha, com o motivo dela.
    /// </summary>
    public static IReadOnlyList<ConnectionCheckGroup> Of(StructuralModel model, IReadOnlyList<ConnectionCheckResult> results)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(results);
        var sections = model.Members.ToDictionary(m => m.Id, m => (m.Section.Name, m.Material.Name));
        object Key(ConnectionCheckResult r)
        {
            var c = r.Connection;
            if (r.Problem is not null || r.Trail is null)
            {
                return c.Id;
            }

            var others = string.Join("|", ((c as GenericConnection)?.OtherMembers ?? []).Select(id => sections.GetValueOrDefault(id).ToString()).Order(StringComparer.Ordinal));
            var block = c is ColumnBaseConnection b ? (b.Fck, b.ConcreteAreaRatio) : default;
            return (c.GetType(), c.Face, sections.GetValueOrDefault(c.SupportingMember), sections.GetValueOrDefault(c.SupportedMember), others, block,
                (ConnectionChoices.Detail(c), c is GenericConnection g ? Measures(g) : "", Utilization(r) <= 1, string.Join("|", r.Pending)));
        }

        return [.. results.GroupBy(Key).Select(g => new ConnectionCheckGroup(g.MaxBy(Utilization)!, [.. g.OrderBy(r => r.Connection.Id)]))];
    }

    private static double Utilization(ConnectionCheckResult r) =>
        r.Trail?.All().Select(s => s.Verdict?.Utilization).OfType<double>().DefaultIfEmpty(0).Max() ?? double.PositiveInfinity;

    /// <summary>As medidas que a conta lê, sem a posição nem o lado (a ligação espelhada é igual), ao décimo de milímetro.</summary>
    private static string Measures(GenericConnection g)
    {
        static string N(double metres) => Math.Round(metres * 1e4).ToString(System.Globalization.CultureInfo.InvariantCulture);
        static string Area(IReadOnlyList<(double U, double V)> p) =>
            N(Math.Sqrt(Math.Abs(Enumerable.Range(0, p.Count).Sum(i => p[i].U * p[(i + 1) % p.Count].V - p[(i + 1) % p.Count].U * p[i].V)) / 2));
        static string Bolts(BoltGroup b) => $"{b.Grade} {N(b.Diameter)}x{b.Rows}x{b.Columns}x{N(b.Pitch)}x{N(b.Gauge)}";
        return g.Template + "|" + string.Join("|", g.Operations.Where(o => o.Enabled).Select(o => o switch
        {
            PlateOperation p => $"chapa {N(p.Thickness)} {Area(p.Outline)} {p.Steel}",
            BoltOperation b => "parafuso " + Bolts(b.Layout),
            AnchorOperation a => "chumbador " + Bolts(a.Layout) + N(a.Embedment),
            WeldOperation w => $"solda {N(w.Weld.Leg)} {N(w.Weld.Length)} {w.Weld.ElectrodeStrength}",
            StiffenerOperation s => $"enrijecedor {N(s.Thickness)}",
            ProfileOperation p => $"perfil {p.Profile} {N(p.Length)}",
            ExtendOperation e => "prolonga " + N(e.Distance),
            _ => o.GetType().Name,
        }).Order(StringComparer.Ordinal));
    }

    /// <summary>Números em ordem, com as sequências abreviadas: "3, 5 a 8, 12".</summary>
    public static string Ids(IEnumerable<int> ids)
    {
        var runs = new List<(int From, int To)>();
        foreach (var i in ids.Distinct().Order())
        {
            if (runs.Count > 0 && runs[^1].To == i - 1)
            {
                runs[^1] = (runs[^1].From, i);
            }
            else
            {
                runs.Add((i, i));
            }
        }

        return string.Join(", ", runs.Select(r => r.From == r.To ? $"{r.From}" : r.To == r.From + 1 ? $"{r.From}, {r.To}" : $"{r.From} a {r.To}"));
    }
}
