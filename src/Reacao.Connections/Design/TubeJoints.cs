using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Uma saída para o nó soldado de tubo que reprova, já verificada: <see cref="TubeJoints.Gusset"/> (cartela soldada no
/// banzo, sem trocar perfil) ou <see cref="TubeJoints.ThickerChord"/> (banzo do mesmo diâmetro ou das mesmas faces, com
/// parede mais grossa, em <paramref name="Designation"/>). <paramref name="Text"/> diz qual é e por quê.
/// </summary>
public sealed record JointRemedy(string Kind, string Text, double Utilization, string? Designation = null);

/// <summary>Aproveitamento de um nó soldado de tubo, com a verificação e as saídas que passam (vazias se o nó passa).</summary>
public sealed record TubeJointResult(int Node, int Chord, IReadOnlyList<int> Braces, string? Combination, double Utilization, CalcStep Trail,
    IReadOnlyList<JointRemedy> Remedies);

/// <summary>
/// Nós soldados de tubo das treliças (ADR 0165): o cálculo único do aproveitamento do nó, usado pela verificação das
/// ligações e pela troca pelo mais leve, e as saídas quando ele reprova. O programa só propõe: não troca perfil nem
/// ligação sozinho.
/// </summary>
public static class TubeJoints
{
    /// <summary>Saída: cartela soldada no banzo no lugar do nó soldado.</summary>
    public const string Gusset = "cartela";

    /// <summary>Saída: banzo com parede mais grossa.</summary>
    public const string ThickerChord = "banzo";

    /// <summary>
    /// Todos os nós soldados de tubo do modelo com as seções de agora: os que já estão em
    /// <see cref="StructuralModel.Connections"/> e os que o gerador faria nos nós ainda sem ligação. Com
    /// <paramref name="remedies"/>, os que reprovam trazem as saídas que passam.
    /// </summary>
    public static IReadOnlyList<TubeJointResult> Check(StructuralModel model, IDesignForces forces, bool remedies = true)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        static bool Joint(SteelConnection c) => c is GenericConnection { Template: nameof(BracingTemplates.TubeJoint) };
        var joints = model.Connections.Where(Joint).Concat(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.Where(Joint))
            .Cast<GenericConnection>().ToList();
        var results = new List<TubeJointResult>();
        foreach (var c in joints)
        {
            if (BracingTemplates.ReadTubeJoint(model, c) is not { } j)
            {
                continue;
            }

            var (name, trail) = BracingDesign.TubeJointTrail(model, forces, c, j.Chord, j.Braces, null);
            var u = trail.Verdict!.Utilization;
            results.Add(new TubeJointResult(c.Node, j.Chord.Id, j.Braces.Select(b => b.Brace.Id).ToList(), name, u, trail,
                remedies && !trail.Verdict.Ok ? Remedies(model, forces, c, u) : []));
        }

        return results;
    }

    /// <summary>
    /// As saídas que passam para o nó <paramref name="c"/> (reprovado com <paramref name="utilization"/>), a recomendada
    /// primeiro: a cartela, que não troca perfil; depois o banzo mais fino de parede que passe. Vazia se nenhuma passa.
    /// </summary>
    public static IReadOnlyList<JointRemedy> Remedies(StructuralModel model, IDesignForces forces, GenericConnection c, double utilization) =>
        Attempt(model, forces, c, utilization).Found;

    /// <summary>As saídas que passam e, se nenhuma passa, o que reprova em cada tentativa.</summary>
    internal static (IReadOnlyList<JointRemedy> Found, string Failed) Attempt(StructuralModel model, IDesignForces forces, GenericConnection c, double utilization)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        if (BracingTemplates.ReadTubeJoint(model, c) is not { } j)
        {
            return ([], "");
        }

        static string Worst(CalcStep t) => t.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).MaxBy(x => x.Verdict!.Utilization) is { } w
            ? $"\"{w.Title}\" ({w.Verdict!.Utilization:0.00})" : "";
        var failed = new List<string>();

        var (_, trail) = BracingDesign.TubeJointTrail(model, forces, c, j.Chord, j.Braces, null);
        var why = Worst(trail);
        var ids = string.Join(", ", j.Braces.Select(b => b.Brace.Id));
        var found = new List<JointRemedy>();

        var g = BracingTemplates.GussetInstead(model, forces, c);
        var gr = g is null ? null : BracingDesign.Governing(model, forces, g);
        if (gr is { Trail: { Verdict.Ok: true } gt })
        {
            var h1 = g!.Operations.OfType<WeldOperation>().First(w => w.TargetIsMember && w.Target == j.Chord.Id).Weld.Length;
            found.Add(new JointRemedy(Gusset,
                $"cartela soldada no banzo (barra {j.Chord.Id}), com as diagonais {ids} ligadas nela: aproveitamento {gt.Verdict!.Utilization:0.00}. "
                + $"O nó soldado reprova em {why}; a cartela espalha a força das diagonais por {h1 * 1000:0} mm da parede do banzo "
                + "(EN 1993-1-8, tabela 7.5 ou 7.13) e nenhum perfil muda.",
                gt.Verdict!.Utilization));
        }
        else
        {
            failed.Add(gr is { Trail: { } bad } ? $"a cartela reprova em {Worst(bad)}" : gr is { Problem: { } problem } ? $"a cartela não verifica ({problem})" : "a cartela não cabe no nó");
        }

        var cs = BracingDesign.Section(j.Chord)!;
        if (j.Chord.Section.Profile is { } reference && ProfileCatalogs.WithUser.FirstOrDefault(x => x.Name == reference.Catalog) is { } catalog)
        {
            var round = cs.Shape == BraceShape.CircularTube;
            var thicker = catalog.Profiles
                .Select(p => (Profile: p, Section: BracingDesign.Section(new Member(j.Chord.Id, j.Chord.Start, j.Chord.End, p.ToCoreSection(), j.Chord.Material) { Design = j.Chord.Design })))
                .Where(x => x.Section is { } s && s.Shape == cs.Shape && Math.Abs(s.Width - cs.Width) < 1e-6
                    && (round || Math.Abs(BracingTemplates.Breadth(s) - BracingTemplates.Breadth(cs)) < 1e-6) && s.Thickness > cs.Thickness + 1e-9)
                .OrderBy(x => x.Section!.Area);
            CalcStep? last = null;
            foreach (var (p, s) in thicker)
            {
                var (_, t) = BracingDesign.TubeJointTrail(model, forces, c, j.Chord, j.Braces, s);
                if (t.Verdict!.Ok)
                {
                    found.Add(new JointRemedy(ThickerChord,
                        $"banzo {p.Designation} na barra {j.Chord.Id} (mesm{(round ? "o diâmetro" : "as faces")}, parede de {s!.Thickness * 1000:0.##} mm em vez de "
                        + $"{cs.Thickness * 1000:0.##} mm): aproveitamento do nó {t.Verdict.Utilization:0.00}. O nó reprova em {why}, que "
                        + "cresce com a parede do banzo; a troca vale para o banzo inteiro e passa pela verificação da barra.",
                        t.Verdict.Utilization, p.Designation));
                    break;
                }

                last = t;
            }

            if (!found.Any(x => x.Kind == ThickerChord))
            {
                failed.Add(last is null ? "não há banzo de parede mais grossa no catálogo" : $"o banzo de parede mais grossa do catálogo ainda reprova em {Worst(last)}");
            }
        }

        return (found, string.Join("; ", failed));
    }

    /// <summary>O passo "Saída proposta" da verificação do nó que reprova, sem veredito: diz a saída recomendada e as outras.</summary>
    internal static CalcStep Proposal((IReadOnlyList<JointRemedy> Found, string Failed) attempt) => new()
    {
        Id = "ligacao.no-tubo.saida",
        Title = "Saída proposta",
        Comment = attempt.Found is not { Count: > 0 } remedies
            ? $"Nenhuma saída automática passa: {attempt.Failed}. Reveja as diagonais ou a geometria da treliça."
            : string.Join(" ", remedies.Select((r, i) => (i == 0 ? "Recomendado: " : "Também passa: ") + r.Text)) + " Nada foi trocado no modelo.",
    };
}
