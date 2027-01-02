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
    IReadOnlyList<JointRemedy> Remedies)
{
    /// <summary>
    /// Aproveitamento das contas do nó sem a pendência do nó em vários planos fora da norma (<see cref="BracingDesign.MultiplanarId"/>):
    /// a troca pelo mais leve guarda essas contas, que valem como mínimo, mesmo com o nó pendente.
    /// </summary>
    public double Calculated => Trail.All().Any(s => s.Id == BracingDesign.MultiplanarId)
        ? Trail.All().Where(s => s.Steps.Count == 0 && s.Verdict is not null && s.Id != BracingDesign.MultiplanarId).Select(s => s.Verdict!.Utilization).DefaultIfEmpty().Max()
        : Utilization;
}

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
    /// <paramref name="remedies"/>, os que reprovam trazem as saídas que passam. Com <paramref name="nodes"/>, só esses nós.
    /// </summary>
    public static IReadOnlyList<TubeJointResult> Check(StructuralModel model, IDesignForces forces, bool remedies = true, IReadOnlySet<int>? nodes = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        static bool Joint(SteelConnection c) => c is GenericConnection { Template: nameof(BracingTemplates.TubeJoint) };
        var joints = model.Connections.Where(c => Joint(c) && nodes?.Contains(c.Node) != false).Concat(BracingTemplates.Generate(model, new ConnectionPreference(), forces, nodes: nodes, gussets: false).Connections.Where(Joint))
            .Cast<GenericConnection>().ToList();
        var results = new List<TubeJointResult>();
        foreach (var c in joints)
        {
            // Diagonal fora do resultado: o nó fica de fora, em vez de aproveitamento zero.
            if (BracingTemplates.ReadTubeJoint(model, c) is not { } j || ConnectionChecks.Unread(model, forces, c) is not null)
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
                + "(EN 1993-1-8, tabela 7.5 ou 7.12) e nenhum perfil muda.",
                gt.Verdict!.Utilization));
        }
        else
        {
            failed.Add(gr is { Trail: { } bad } ? $"a cartela reprova em {Worst(bad)}" : gr is { Problem: { } problem } ? $"a cartela não verifica ({problem})" : "a cartela não cabe no nó");
        }

        var cs = BracingDesign.Section(j.Chord)!;
        var round = cs.Shape == BraceShape.CircularTube;
        CalcStep? last = null;
        foreach (var (p, s) in Thicker(j.Chord))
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

        return (found, string.Join("; ", failed));
    }

    /// <summary>
    /// Os perfis do catálogo do tubo <paramref name="tube"/> com as mesmas medidas externas (diâmetro, ou as duas faces) e
    /// parede mais grossa, do mais leve ao mais pesado; vazio se a barra não vem de catálogo.
    /// </summary>
    internal static IEnumerable<(CatalogProfile Profile, BraceSection Section)> Thicker(Member tube)
    {
        if (BracingDesign.Section(tube) is not { Tube: true } cs || tube.Section.Profile is not { } reference
            || ProfileCatalogs.WithUser.FirstOrDefault(x => x.Name == reference.Catalog) is not { } catalog || !catalog.TryFind(reference.Designation, out var own))
        {
            return [];
        }

        var round = cs.Shape == BraceShape.CircularTube;
        // As medidas de fora antes de montar a seção: o gerador chama isto a cada cartela que reprova, e montar o catálogo inteiro
        // levava minutos no galpão de 10 × 20 m.
        return catalog.Profiles
            .Where(p => p.Shape == own.Shape && Math.Abs(p.Properties.Width - own.Properties.Width) < 1e-6 && Math.Abs(p.Properties.Height - own.Properties.Height) < 1e-6)
            .Select(p => (Profile: p, Section: BracingDesign.Section(new Member(tube.Id, tube.Start, tube.End, p.ToCoreSection(), tube.Material) { Design = tube.Design })))
            .Where(x => x.Section is { } s && s.Shape == cs.Shape && Math.Abs(s.Width - cs.Width) < 1e-6
                && (round || Math.Abs(BracingTemplates.Breadth(s) - BracingTemplates.Breadth(cs)) < 1e-6) && s.Thickness > cs.Thickness + 1e-9)
            .OrderBy(x => x.Section!.Area)
            .Select(x => (x.Profile, x.Section!));
    }

    /// <summary>
    /// Os tubos cuja parede não aguenta a cartela soldada neles (<see cref="BracingDesign.ChordWall"/>), com as ligações do
    /// modelo e as que o gerador faria nos nós ainda sem ligação. Com <paramref name="nodes"/>, só esses nós.
    /// </summary>
    public static IReadOnlyList<(int Node, int Tube)> ThinWalls(StructuralModel model, IDesignForces forces, IReadOnlySet<int>? nodes = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var tubes = model.Members.Where(m => BracingDesign.Section(m) is { Tube: true }).ToDictionary(m => m.Id);
        var at = tubes.Values.SelectMany(m => new[] { m.Start.Id, m.End.Id }).Where(n => nodes?.Contains(n) != false).ToHashSet();
        if (at.Count == 0)
            return [];
        return model.Connections.Concat(BracingTemplates.Generate(model, new ConnectionPreference(), forces, nodes: at).Connections)
            .OfType<GenericConnection>().Where(c => at.Contains(c.Node) && tubes.ContainsKey(c.SupportingMember))
            .Where(c => BracingTemplates.ReadAll(model, c).Select(r => r.Brace).ToList() is { Count: > 0 } braces
                && BracingDesign.ChordWall(model, forces, c, braces) is { Verdict.Ok: false })
            .Select(c => (c.Node, c.SupportingMember)).Distinct().ToList();
    }

    /// <summary>
    /// "Saída proposta" da cartela soldada na face de um tubo cuja parede reprova mesmo depois de o gerador alongar a
    /// cartela: no tubo retangular, chapa de reforço na face (de 8 a 25 mm, com t_p ≥ 2·t₁ e l_p ≥ h₁ + √(b_p·(b_p − t₁)),
    /// as regras da tabela 7.14 da EN 1993-1-8); e o tubo de parede mais grossa do mesmo catálogo. As duas são verificadas
    /// pela <see cref="BracingDesign.ChordWall"/>; a recomendada (o reforço, que não troca perfil) vem primeiro. Nada muda no modelo.
    /// </summary>
    internal static CalcStep WallProposal(StructuralModel model, IDesignForces forces, GenericConnection c, IReadOnlyList<Member> braces)
    {
        var tube = model.Members.First(m => m.Id == c.SupportingMember);
        var cs = BracingDesign.Section(tube)!;
        var round = cs.Shape == BraceShape.CircularTube;
        var weld = c.Operations.OfType<WeldOperation>().First(w => w.Enabled && w.TargetIsMember && w.Target == tube.Id);
        var (h1, t1) = (weld.Weld.Length, c.Operations.OfType<PlateOperation>().FirstOrDefault(o => o.Id == weld.Part)?.Thickness ?? 0);
        var (found, failed) = (new List<string>(), new List<string>());
        if (round)
        {
            failed.Add("a EN 1993-1-8 não tem chapa de reforço para a parede de tubo circular, e a cartela passante que o gerador tenta também reprova ou não cabe");
        }
        else
        {
            var bp = Math.Max(cs.Width, BracingTemplates.Breadth(cs)) - 2 * cs.Thickness;
            var lp = h1 + Math.Sqrt(bp * Math.Max(0, bp - t1));
            var plates = new[] { 0.008, 0.0095, 0.0125, 0.016, 0.019, 0.0224, 0.025 }.Where(t => t >= 2 * t1 - 1e-9 && t > cs.Thickness).ToList();
            var hit = plates.Select(t => (T: t, Step: BracingDesign.ChordWall(model, forces, c, braces, plate: t, plateLength: lp))).FirstOrDefault(x => x.Step is { Verdict.Ok: true });
            if (hit.Step is { } ok)
            {
                found.Add($"chapa de reforço de {hit.T * 1000:0.#} mm soldada na face do tubo (barra {tube.Id}), de {bp * 1000:0} × {Math.Ceiling(lp * 100) * 10:0} mm, "
                    + $"sob a cartela: aproveitamento {ok.Verdict!.Utilization:0.00}. A cartela passa a se apoiar numa chapa mais grossa que a parede, que leva a "
                    + "força às paredes laterais, e nenhum perfil muda.");
            }
            else
            {
                failed.Add(plates.Count == 0 ? "a chapa de reforço passaria de 25 mm (t_p ≥ 2·t₁)" : "a chapa de reforço de até 25 mm ainda reprova");
            }
        }

        var last = (Profile: (CatalogProfile?)null, Step: (CalcStep?)null);
        foreach (var (p, s) in Thicker(tube))
        {
            var step = BracingDesign.ChordWall(model, forces, c, braces, tubeAs: s);
            last = (p, step);
            if (step is { Verdict.Ok: true })
            {
                found.Add($"tubo {p.Designation.Replace("Tubo ", "", StringComparison.Ordinal)} na barra {tube.Id} (mesm{(round ? "o diâmetro" : "as faces")}, parede de {s.Thickness * 1000:0.##} mm em vez de "
                    + $"{cs.Thickness * 1000:0.##} mm): aproveitamento {step.Verdict!.Utilization:0.00}. A resistência da parede cresce com t₀²; a troca vale para a "
                    + "barra inteira e passa pela verificação dela.");
                break;
            }
        }

        if (!found.Any(x => x.StartsWith("tubo ", StringComparison.Ordinal)))
        {
            failed.Add(last.Profile is null ? "não há tubo de parede mais grossa no catálogo" : $"o tubo {last.Profile.Designation} ainda reprova ({last.Step?.Verdict?.Utilization:0.00})");
        }

        var why = $"A cartela tem {h1 * 1000:0} mm ao longo do tubo; o gerador já a alonga até 4 vezes a face ou metade da barra.{(round ? "" : " Chapa passante não é proposta: a EN 1993-1-8:2005 não tem regra para ela.")}";
        return new CalcStep
        {
            Id = "ligacao.contraventamento.parede-saida",
            Title = "Saída proposta",
            Comment = found.Count == 0
                ? $"Nenhuma saída automática passa: {string.Join("; ", failed)}. {why}"
                : string.Join(" ", found.Select((r, i) => (i == 0 ? "Recomendado: " : "Também passa: ") + r)) + $" {why} Nada foi trocado no modelo.",
        };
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
