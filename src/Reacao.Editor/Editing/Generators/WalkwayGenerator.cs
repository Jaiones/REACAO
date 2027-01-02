using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class GeneratorEdits
{
    /// <summary>Distância (m) do banzo ao ponto da transversina onde chega a diagonal de planta.</summary>
    public const double BraceOffset = 0.3;

    /// <summary>Classe de ψ das passarelas de pedestres (ABNT NBR 8681:2025, Tabela 6), a chave do caso de multidão.</summary>
    public const string WalkwayPsiClass = Reacao.Codes.Nbr.Nbr8681.FootbridgePsi;

    /// <summary>
    /// Passarela em treliça (caixão aberto em cima): duas treliças de banzos paralelos de <see cref="TrussLines"/> ao longo de
    /// X, afastadas <paramref name="width"/> em Y, transversinas de piso em cada nó de baixo, travessas em cada nó de cima e
    /// contraventamento de planta nos planos de baixo e de cima (diagonais num sentido só, saindo das transversinas e travessas a
    /// <see cref="BraceOffset"/> do banzo). Banzos, montantes, transversinas e travessas de pórtico (pórticos
    /// transversais); diagonais e contraventamento rotulados. Apoios nos quatro cantos de baixo: fixo num, rótulas móveis em X nos outros.
    /// Cria o caso permanente (peso próprio e piso, <paramref name="deck"/> kN/m²), o de multidão (<paramref name="crowd"/>
    /// kN/m², classe de ψ das passarelas) e a massa do modal pela combinação frequente da vibração do Anexo I da
    /// NBR 8800:2024 (G + 0,1·Q, I.1.5), sem a massa dos materiais (o peso próprio já está no caso permanente).
    /// </summary>
    public static EditCommand Walkway(Vec3 origin, TrussPattern pattern, double span, int panels, double height, double width,
        Section chord, Section web, Section floor, Material material, double deck, double crowd)
    {
        if (!double.IsFinite(width) || width <= DrawEdits.MergeTolerance)
            throw new ArgumentException("A largura da passarela precisa ser positiva.");
        var near = TrussLines(origin, pattern, span, panels, height, height);
        var far = TrussLines(origin + new Vec3(0, width, 0), pattern, span, panels, height, height);
        var across = new Vec3(0, width, 0);
        List<double> Stations(double z) => near.SelectMany(l => new[] { l.Start, l.End }).Where(p => Math.Abs(p.Z - z) < DrawEdits.MergeTolerance)
            .Select(p => p.X).Distinct().Order().ToList();
        var bottom = Stations(origin.Z);
        var top = Stations(origin.Z + height);
        Vec3 At(double x, double z) => new(x, origin.Y, z);

        var lines = new List<TrussLine>();
        lines.AddRange(near);
        lines.AddRange(far);
        // Contraventamento de planta: uma diagonal por painel, todas no mesmo sentido, saindo da transversina (ou da travessa) a
        // uma distância a do banzo. No nó do banzo ficariam a transversina e uma ou duas diagonais, que se sobrepõem (afastá-las
        // pede excentricidade acima de 0,25·d₀); afastadas, cada nó é um T ou Y de tubo.
        var offset = Math.Min(BraceOffset, width / 4);
        IEnumerable<TrussLine> Plan(List<double> xs, double z) => xs.Zip(xs.Skip(1), (a, b) => new TrussLine(
            At(a, z) + new Vec3(0, offset, 0), At(b, z) + new Vec3(0, width - offset, 0), MemberRole.Brace));
        // Transversina (ou travessa) em trechos, partida onde chegam as diagonais.
        IEnumerable<TrussLine> Across(List<double> xs, double z) => xs.SelectMany((x, k) =>
        {
            var ys = new List<double> { 0 };
            if (k > 0) ys.Add(width - offset);
            if (k + 1 < xs.Count) ys.Add(offset);
            ys.Add(width);
            ys = [.. ys.Distinct().Order()];
            return ys.Zip(ys.Skip(1), (a, b) => new TrussLine(At(x, z) + new Vec3(0, a, 0), At(x, z) + new Vec3(0, b, 0), MemberRole.Beam));
        });
        var floors = Across(bottom, origin.Z).ToList();
        var struts = Across(top, origin.Z + height).ToList();
        var bracing = Plan(bottom, origin.Z).Concat(Plan(top, origin.Z + height)).ToList();

        return new EditCommand("edit.generateWalkway", d =>
        {
            var before = d.Members.Keys.ToHashSet();
            // Montantes de pórtico: com as transversinas e as travessas formam os pórticos transversais (os das pontas levam aos
            // apoios o contraventamento de cima); rotulados, o plano de cima balança de lado como mecanismo.
            foreach (var l in lines)
                d = DrawEdits.AddMember(l.Start, l.End, l.Role == MemberRole.Beam ? chord : web, material,
                    l.Role == MemberRole.Beam || Math.Abs(l.Start.X - l.End.X) < DrawEdits.MergeTolerance ? MemberKind.Frame : MemberKind.Truss, l.Role).Apply(d);
            var floorIds = new List<(int Id, double Tributary)>();
            foreach (var l in floors)
            {
                var id = d.NextMemberId;
                var k = bottom.FindIndex(x => Math.Abs(x - l.Start.X) < DrawEdits.MergeTolerance);
                d = DrawEdits.AddMember(l.Start, l.End, floor, material, MemberKind.Frame, MemberRole.Beam).Apply(d);
                floorIds.Add((id, ((k + 1 < bottom.Count ? bottom[k + 1] : bottom[k]) - (k > 0 ? bottom[k - 1] : bottom[k])) / 2));
            }
            foreach (var l in struts)
                d = DrawEdits.AddMember(l.Start, l.End, web, material, MemberKind.Frame, MemberRole.Beam).Apply(d);
            foreach (var l in bracing)
                d = DrawEdits.AddMember(l.Start, l.End, web, material, MemberKind.Truss, MemberRole.Brace).Apply(d);

            // Flecha da treliça inteira pelo banzo inferior de cada lado, com L/350 (ABNT NBR 8800:2024, Tabela B.1, vigas de piso).
            foreach (var y in new[] { origin.Y, origin.Y + width })
            {
                var chordIds = d.Members.Values.Where(m => !before.Contains(m.Id) && m.Design?.Role == MemberRole.Beam
                        && Math.Abs(m.Start.Z - origin.Z) < DrawEdits.MergeTolerance && Math.Abs(m.End.Z - origin.Z) < DrawEdits.MergeTolerance
                        && Math.Abs(m.Start.Y - y) < DrawEdits.MergeTolerance && Math.Abs(m.End.Y - y) < DrawEdits.MergeTolerance)
                    .OrderBy(m => Math.Min(m.Start.X, m.End.X)).Select(m => m.Id).ToList();
                if (chordIds.Count > 1)
                    d = d with
                    {
                        DeflectionGroups = d.DeflectionGroups.Add(new DeflectionGroup($"Passarela {d.DeflectionGroups.Count + 1}", chordIds,
                            new DeflectionLimits { Total = new DeflectionLimit(350) })),
                    };
            }

            var (x0, x1) = (bottom[0], bottom[^1]);
            int Node(double x, double y) => DrawEdits.NodeAt(d, new Vec3(x, y, origin.Z))!.Id;
            d = DrawEdits.SetSupports([Node(x0, origin.Y)], SupportType.Pinned).Apply(d);
            d = DrawEdits.SetSupports([Node(x0, origin.Y + width), Node(x1, origin.Y), Node(x1, origin.Y + width)], SupportType.RollerX).Apply(d);

            // Piso e multidão nas transversinas, pela faixa de cada uma (metade do painel de cada lado).
            ImmutableList<object> Deck(double q) => [.. floorIds.Where(f => q > 0).Select(f => (object)new MemberUniformLoad(d.Members[f.Id], LoadDirection.GlobalZ, -q * f.Tributary))];
            var (g, qk) = (d.NextLoadCaseKey, d.NextLoadCaseKey + 1);
            // Projeto que já tem um caso com o peso próprio (o "Peso próprio" do projeto novo): o G da passarela fica só com o
            // piso, senão as combinações contavam o peso das barras duas vezes.
            var own = d.LoadCases.FirstOrDefault(c => c.IncludeSelfWeight);
            d = d with
            {
                LoadCases = d.LoadCases
                    .Add(new LoadCaseEntry(g, "G passarela", own is null, 1.0, Deck(deck))
                    {
                        Nature = LoadNature.Permanent,
                        Description = own is null ? $"Peso próprio e piso de {deck:0.##} kN/m² nas transversinas."
                            : $"Piso de {deck:0.##} kN/m² nas transversinas (o peso próprio está em \"{own.Name}\").",
                    })
                    .Add(new LoadCaseEntry(qk, "Q multidão", false, 1.0, Deck(crowd))
                    {
                        Nature = LoadNature.Variable,
                        PsiClass = WalkwayPsiClass,
                        Description = $"Multidão de {crowd:0.##} kN/m² no piso (ABNT NBR 7188, passarelas de pedestres).",
                    }),
                NextLoadCaseKey = qk + 1,
                AnalysisCases = d.AnalysisCases with { ModalMass = [.. own is null ? [] : new[] { new CombinationTerm(own.Key, 1.0) }, new CombinationTerm(g, 1.0), new CombinationTerm(qk, 0.1)] },
                // P-Delta ligada, como no galpão: sem ela a passarela não tem apoio lateral que dê B₂ e todas as barras saíam com a
                // pendência ESFORCOS_SEM_2A_ORDEM (galeria até o memorial, 02/01/2027).
                Analysis = d.Analysis with { Modal = d.Analysis.Modal with { MaterialMass = false }, PDelta = d.Analysis.PDelta with { Enabled = true } },
            };
            return d;
        }, lines.Count + floors.Count + struts.Count + bracing.Count);
    }
}
