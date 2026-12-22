using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Verificação de uma ligação do modelo na combinação que governa.</summary>
/// <param name="Connection">A ligação.</param>
/// <param name="Combination">Combinação última de maior cortante na ponta da barra apoiada; nula se a verificação não rodou.</param>
/// <param name="Shear">V_Sd (kN) dessa combinação.</param>
/// <param name="Trail">Trilha com o veredito; nula se a verificação não rodou.</param>
/// <param name="Problem">Por que a verificação não rodou; nulo quando rodou.</param>
public sealed record ConnectionCheckResult(SteelConnection Connection, string? Combination, double Shear, CalcStep? Trail, string? Problem);

/// <summary>
/// Ponto de entrada no nível do modelo (ADR 0160): tira das barras ligadas as espessuras e o aço, e dos esforços de
/// cálculo a cortante na ponta da barra apoiada, e chama a verificação do tipo da ligação.
/// </summary>
public static class ConnectionChecks
{
    /// <summary>
    /// Verifica todas as ligações do modelo na combinação última de maior cortante na ponta da barra apoiada que fica
    /// no nó da ligação.
    /// </summary>
    public static IReadOnlyList<ConnectionCheckResult> Run(StructuralModel model, IDesignForces forces)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var results = new List<ConnectionCheckResult>();
        foreach (var c in model.Connections.OrderBy(c => c.Id))
        {
            // Contraventamento com cartela e emenda de tubo (ADR 0165): pela força axial da diagonal.
            if (c is GenericConnection generic && BracingDesign.Governing(model, forces, generic) is { } brace)
            {
                results.Add(new(c, brace.Combination, 0, brace.Trail, brace.Problem));
                continue;
            }

            if (c is SpliceConnection splice)
            {
                var (combination, spliceTrail, why) = SpliceDesign.Governing(model, forces, splice);
                results.Add(new(c, combination, 0, spliceTrail, why));
                continue;
            }

            if (c is ColumnBaseConnection columnBase)
            {
                var (check, why) = ColumnBaseDesign.Governing(model, forces, columnBase);
                results.Add(new(c, check?.Combination, check?.Shear ?? 0, check?.Result.Trail, why));
                continue;
            }

            var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
            if (beam is null || (beam.Start.Id != c.Node && beam.End.Id != c.Node))
            {
                results.Add(new(c, null, 0, null, $"A barra apoiada {c.SupportedMember} não chega ao nó {c.Node}."));
                continue;
            }

            var governing = GoverningShear(model, forces, c, beam);
            var (trail, problem) = Check(model, c, governing.V);
            results.Add(new(c, governing.Name.Length > 0 ? governing.Name : null, governing.V, trail, problem));
        }

        // Peças de ligações diferentes no mesmo nó que se cruzam: a ligação não monta, mesmo passando nas contas.
        foreach (var x in ConnectionInterference.Find(model))
        {
            foreach (var (own, part, other, otherPart) in new[] { (x.ConnectionA, x.PartA, x.ConnectionB, x.PartB), (x.ConnectionB, x.PartB, x.ConnectionA, x.PartA) })
            {
                if (results.FirstOrDefault(r => r.Connection.Id == own)?.Trail is not { } t)
                {
                    continue;
                }

                t.Add(new CalcStep
                {
                    Id = $"interferencia.{other}.{part}.{otherPart}",
                    Title = "Interferência",
                    Comment = $"A peça {part} cruza a peça {otherPart} da ligação {other} ({x.Depth * 1000:F0} mm): a ligação não monta.",
                    Value = x.Depth,
                    Unit = "m",
                    Verdict = new TrailVerdict(false, 1),
                });
                t.Verdict = new TrailVerdict(false, Math.Max(1, t.Verdict?.Utilization ?? 0));
            }
        }

        return results;
    }

    /// <summary>Combinação última de maior cortante na alma, na ponta da barra apoiada que fica no nó da ligação.</summary>
    internal static (string Name, double V) GoverningShear(StructuralModel model, IDesignForces forces, SteelConnection c, Member beam)
    {
        var web = beam.Section.AxisOnLocalY == SectionAxis.Y ? (Func<SectionForces, double>)(f => f.Vy) : f => f.Vz;
        return forces.Combinations.Where(x => x.Ultimate).Select(x => x.Name)
            .Select(name =>
            {
                var stations = forces.Stations(beam.Id, name);
                var end = stations.Count == 0 ? null : beam.Start.Id == c.Node ? stations[0] : stations[^1];
                return (Name: name, V: end is null ? 0 : Math.Abs(web(end)));
            })
            .DefaultIfEmpty((Name: "", V: 0))
            .MaxBy(x => x.V);
    }

    /// <summary>Verifica a ligação para a cortante dada (kN). Devolve a trilha, ou o motivo de não verificar.</summary>
    public static (CalcStep? Trail, string? Problem) Check(StructuralModel model, SteelConnection c, double shear)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (c is ColumnBaseConnection or SpliceConnection)
        {
            return (null, $"Ligação {c.Id}: base e emenda precisam de N e M; use Run, ColumnBaseDesign ou SpliceDesign.");
        }

        var beam = model.Members.FirstOrDefault(m => m.Id == c.SupportedMember);
        var support = model.Members.FirstOrDefault(m => m.Id == c.SupportingMember);
        if (beam is null || support is null)
        {
            return (null, $"Ligação {c.Id}: barra {(beam is null ? c.SupportedMember : c.SupportingMember)} fora do modelo.");
        }

        if (Dimension(beam, "tw") is not { } tw)
        {
            return (null, $"Ligação {c.Id}: a barra {beam.Id} não tem perfil I de catálogo (falta a espessura da alma).");
        }

        if (Dimension(support, c.Face == SupportFace.ColumnFlange ? "tf" : "tw") is not { } ts)
        {
            return (null, $"Ligação {c.Id}: a barra {support.Id} não tem perfil I de catálogo.");
        }

        try
        {
            return c switch
            {
                DoubleAngleConnection a => (DoubleAngleDesign.Check(a, tw, beam.Material.Name, ts, support.Material.Name, shear), null),
                ShearPlateConnection p => (ShearPlateDesign.Check(p, tw, beam.Material.Name, shear, Dimension(beam, "d") ?? 0, ts, support.Material.Name), null),
                EndPlateConnection p => (EndPlateDesign.Check(p, tw, beam.Material.Name, ts, support.Material.Name, shear), null),
                _ => (null, $"Ligação {c.Id}: verificação de {c.GetType().Name} ainda não feita."),
            };
        }
        catch (ArgumentException e)
        {
            return (null, $"Ligação {c.Id}: {e.Message}");
        }
    }

    /// <summary>Dimensão (m) do perfil I de catálogo da barra, pelo nome do catálogo ("d", "tw", "tf"...).</summary>
    internal static double? Dimension(Member m, string name)
    {
        if (m.Section.Profile is not { } reference
            || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var profile)
            || profile.Shape is not (ProfileShape.ParallelFlangeI or ProfileShape.TaperedFlangeI)
            || !profile.Dimensions.TryGetValue(name, out var mm))
        {
            return null;
        }

        return mm / 1000;
    }
}
