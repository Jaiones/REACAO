using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Interop.Ifc;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Seções e materiais de partida da proposta pela planta IFC. Viga retangular de concreto ("Ret bxh") fica com a largura da
/// parede embaixo, quando cabe, sem passar de b e sem ficar abaixo de 12 cm (ABNT NBR 6118:2023, item 13.2.2).
/// </summary>
public sealed record IfcStructureChoice(string Column, string Beam, string Material, double SlabThickness, string SlabMaterial)
{
    /// <summary>Concreto armado: pilar 20×40, viga 15×40 (largura pela parede), laje maciça de 12 cm, C25.</summary>
    public static IfcStructureChoice Concrete { get; } = new("Ret 20x40", "Ret 15x40", "C25", 0.12, "C25");

    /// <summary>Aço (padrões do gerador de prédio, PR #1203): pilar W 360 x 32,9 e viga W 360 x 44,6 em A572-50; laje de 12 cm em C25.</summary>
    public static IfcStructureChoice Steel { get; } = new("W 360 x 32,9", "W 360 x 44,6", "ASTM A572 Grau 50", 0.12, "C25");

    /// <summary>
    /// Pré-dimensionamento em concreto: pilar de 14 a 18 cm embutido na parede fina (abaixo de 19 cm), com os esforços
    /// majorados por γn (NBR 6118:2023, 13.2.3); falso = lado mínimo de 19 cm, saliente na parede fina.
    /// </summary>
    public bool ThinColumns { get; init; } = true;

    /// <summary>Seção da viga sobre parede de espessura <paramref name="wall"/> (m).</summary>
    public string BeamOn(double wall)
    {
        var m = Regex.Match(Beam, @"^Ret (\d+)x(\d+)$");
        if (!m.Success || !(wall > 0))
            return Beam;
        var b = Math.Clamp((int)Math.Floor(wall * 100 + 1e-6), 12, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));
        return $"Ret {b}x{m.Groups[2].Value}";
    }
}

/// <summary>
/// Proposta de pilares, vigas e lajes pela planta do IFC de arquitetura (<see cref="IfcStructureLayout"/>), como as do
/// assistente: cada item é aprovado ou recusado pelo usuário, e nada entra no modelo antes disso. A seção e o material são
/// os de <see cref="IfcStructureChoice"/> (a tela pode trocar depois e o dimensionamento confere).
/// </summary>
public static class IfcStructureProposal
{
    /// <summary>Fração da rigidez elástica à torção das vigas de concreto propostas (NBR 6118:2023, 14.6.7.2).</summary>
    public const double CompatibilityTorsion = 0.15;

    /// <summary>
    /// Esbeltez máxima do pilar pré-dimensionado (λ = 3,46·ℓ/b): 60 deixa o pilar de pórtico, que recebe momento das vigas,
    /// longe da faixa em que a 2ª ordem manda (com 90, os pilares de 4,57 m da Clínica reprovavam à flexo-compressão).
    /// </summary>
    public const double MaxColumnSlenderness = 60;

    /// <summary>Nome de quem propõe, no registro da sessão.</summary>
    public const string Client = "planta IFC";

    /// <summary>
    /// Operações da proposta: pilares, vigas, lajes e o apoio na base dos pilares mais baixos. Barras que já existem no
    /// modelo (mesmos nós nas duas pontas) ficam fora.
    /// </summary>
    public static IReadOnlyList<ProposalOperation> Operations(ModelDocument d, IfcStructureLayout layout, IfcStructureChoice choice,
        string support = "engaste") => Build(d, layout, choice, preSize: false, support: support).Operations;

    /// <summary>
    /// Operações e, para cada uma, o pavimento e o tipo (<c>pilar</c>, <c>viga</c>, <c>laje</c> ou <c>apoio</c>), para a tela
    /// aprovar por pavimento e por tipo. Com <paramref name="preSize"/> e material de concreto (<c>Cnn</c>), cada peça sai
    /// pré-dimensionada por <see cref="PreDesign"/> (vigas pelo vão, pilares pela área de influência e pelos pavimentos acima,
    /// lajes pelos vãos), no lugar das seções fixas de <paramref name="choice"/>; em aço ficam as seções fixas.
    /// </summary>
    public static (IReadOnlyList<ProposalOperation> Operations, IReadOnlyList<(string Storey, string Kind)> Items) Build(ModelDocument d,
        IfcStructureLayout layout, IfcStructureChoice choice, bool preSize, bool slabs = true, string support = "engaste",
        ICollection<string>? warnings = null)
    {
        bool Exists(Vec3 a, Vec3 b) => DrawEdits.NodeAt(d, a) is { } na && DrawEdits.NodeAt(d, b) is { } nb && d.Members.Values.Any(m =>
            (m.Start.Id == na.Id && m.End.Id == nb.Id) || (m.Start.Id == nb.Id && m.End.Id == na.Id));
        var fck = preSize && Regex.Match(choice.Material, @"^C(\d+)$") is { Success: true } mf
            ? double.Parse(mf.Groups[1].Value, CultureInfo.InvariantCulture) : (double?)null;
        // viga de concreto com a torção de compatibilidade aliviada (NBR 6118:2023, 14.6.7.2): sem isso, viga curta que recebe
        // viga no meio reprova à torção por um esforço que a fissuração alivia
        var concrete = Regex.IsMatch(choice.Material, @"^C\d+$");
        var ops = new List<ProposalOperation>();
        var items = new List<(string, string)>();
        var columnSections = fck is { } fc ? Stacked(layout, layout.Columns.ToDictionary(c => c, c => ColumnSection(layout, c, fc, choice.ThinColumns)),
            c => ColumnSection(layout, c, fc, thin: false)) : null;
        foreach (var c in layout.Columns.Where(c => !Exists(new(c.X, c.Y, c.Bottom), new(c.X, c.Y, c.Top))))
        {
            // aço com as seções de partida (não trocadas pelo usuário): o pilar sai pelo comprimento e pela carga, não fixo
            var (section, roll) = columnSections is not null ? columnSections[c] : (choice == IfcStructureChoice.Steel ? SteelColumn(layout, c) : choice.Column, null);
            ops.Add(new AddMemberOp(c.X, c.Y, c.Bottom, c.X, c.Y, c.Top, section, choice.Material, Funcao: "pilar", Rotacao: roll));
            items.Add((c.Storey, "pilar"));
        }

        var thinCount = ops.OfType<AddMemberOp>().Count(o => o.Secao is { } sec && Regex.Match(sec, @"^Ret (\d+)x(\d+)$") is { Success: true } m
            && Math.Min(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) < 19);
        if (thinCount > 0)
            warnings?.Add($"{thinCount} pilar(es) de 14 a 18 cm embutido(s) em parede fina, com os esforços majorados por γn (NBR 6118, 13.2.3): se algum reprovar, troque por 19 cm ou desligue a opção de pilar em parede fina.");

        var split = layout.Beams.SelectMany(b => Split(layout, b)).ToList();
        var sections = split.Select(b => fck is { } fb ? BeamSection(layout, b, warnings, fb) : choice == IfcStructureChoice.Steel ? SteelBeam(layout, b) : choice.BeamOn(b.WallThickness)).ToList();
        if (fck is not null)
            Carriers(layout, split, sections);
        // Topo do último lance de pilar fino: a viga da parede fina (12 cm) fica tão larga quanto ele, para as barras do pilar
        // dobrarem dentro dela (sem isso, ANCORAGEM_TOPO_PILAR no Duplex); sai 1 cm de cada lado da parede, como o pilar.
        if (columnSections is not null)
            for (var k = 0; k < split.Count; k++)
            {
                var b = split[k];
                if (Regex.Match(sections[k], @"^Ret (\d+)x(\d+)$") is not { Success: true } bm)
                    continue;
                var width = int.Parse(bm.Groups[1].Value);
                var need = layout.Columns.Where(c => Math.Abs(c.Top - b.Z) < Near
                        && ((Math.Abs(c.X - b.X1) < Near && Math.Abs(c.Y - b.Y1) < Near) || (Math.Abs(c.X - b.X2) < Near && Math.Abs(c.Y - b.Y2) < Near))
                        && !layout.Columns.Any(o => Math.Abs(o.Bottom - c.Top) < Near && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near))
                    .Select(c => Regex.Match(columnSections[c].Section, @"^Ret (\d+)x(\d+)$")).Where(m => m.Success)
                    .Select(m => Math.Min(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))).Where(t => t < 19).DefaultIfEmpty(0).Max();
                if (need > width)
                    sections[k] = $"Ret {need}x{bm.Groups[2].Value}";
                // e pelo menos TopThinBeam de altura, se couber na folga: no Duplex o 16 × 50 sob vigas de 45 cm ficava em 1,13
                // na ancoragem do topo, e com vigas de 50 cm passa (conferido pela thread dos pilares, com o modelo recalculado)
                var height = int.Parse(bm.Groups[2].Value);
                if (need > 0 && height < TopThinBeam * 100 - 1e-9 && TopThinBeam <= b.Clearance + 1e-9)
                    sections[k] = $"Ret {Math.Max(need, width)}x{TopThinBeam * 100:0}";
            }
        for (var k = 0; k < split.Count; k++)
        {
            var b = split[k];
            if (Exists(new(b.X1, b.Y1, b.Z), new(b.X2, b.Y2, b.Z)))
                continue;
            ops.Add(new AddMemberOp(b.X1, b.Y1, b.Z, b.X2, b.Y2, b.Z, sections[k], choice.Material, Funcao: "viga", Torcao: concrete ? CompatibilityTorsion : null, Insercao: "topo"));
            items.Add((b.Storey, "viga"));
        }

        var top = layout.Slabs.Select(s => s.Z).DefaultIfEmpty(0).Max();
        foreach (var s in slabs ? layout.Slabs : [])
        {
            // 9 cm no mínimo: com 2,5 cm de cobrimento nas duas faces e as barras das duas direções (3 φ10), a laje de 8 cm
            // não tem altura útil na segunda camada, e a verificação dela reprova à flexão por qualquer momento (Duplex: 2 lajes)
            var h = fck is null ? choice.SlabThickness : Math.Max(PreDesign.Slab(s.ShortSpan, s.LongSpan, fixedEdges: 0, roof: s.Z >= top - 1e-6), MinSlab);
            // a laje da arquitetura tem o topo no nível do pavimento: o contorno fica na face de cima, como a viga (só desenho)
            ops.Add(new PlateOp(s.Outline.Select(p => new[] { p.X, p.Y, s.Z }).ToList(), h, choice.SlabMaterial, Alinhamento: "topo"));
            items.Add((s.Storey, "laje"));
        }

        if (layout.Columns.Count > 0)
        {
            // Apoio em todo pé de pilar que não nasce em outro pilar nem em viga: no IFC o piso nem sempre é um só (no Duplex,
            // pilar com base a 0 ficava solto porque outro descia mais e só o mais baixo recebia apoio).
            var bases = layout.Columns.Where(c => !layout.Columns.Any(o => Math.Abs(o.Top - c.Bottom) < Near && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near)
                && !layout.Beams.Any(b => Math.Abs(b.Z - c.Bottom) < Near && OnOutline([(b.X1, b.Y1), (b.X2, b.Y2)], (c.X, c.Y)))).ToList();
            if (bases.Count > 0)
            {
                ops.Add(new SetSupportOp(bases.Select(c => new[] { c.X, c.Y, c.Bottom }).ToList(), support));
                items.Add((bases.MinBy(c => c.Bottom)!.Storey, "apoio"));
            }
        }

        return (ops, items);
    }

    private const double Near = 0.05;

    /// <summary>Menor laje maciça proposta (m): 2 × 2,5 cm de cobrimento (laje, CAA II, NBR 6118:2023, Tabela 7.2) + 3 φ10 + 1 cm.</summary>
    private const double MinSlab = 0.09;

    private static string Ret(double b, double h) => FormattableString.Invariant($"Ret {Math.Round(b * 100):0}x{Math.Round(h * 100):0}");

    /// <summary>
    /// Viga pelo vão, com a largura da parede (12 cm no mínimo). Periférica quando só uma laje proposta encosta nela; apoia
    /// outra quando uma ponta dela fica sem pilar (encontro em que a planta tirou o pilar e uma viga descansa na outra).
    /// Viga mais alta que a folga sobre a porta ou janela embaixo desce até a folga, com aviso (ou só aviso, se a folga não
    /// cabe a viga mínima).
    /// </summary>
    private static string BeamSection(IfcStructureLayout layout, IfcProposedBeam b, ICollection<string>? warnings, double fck = 25)
    {
        var mid = ((b.X1 + b.X2) / 2, (b.Y1 + b.Y2) / 2);
        var sides = layout.Slabs.Count(s => Math.Abs(s.Z - b.Z) < Near && OnOutline(s.Outline, mid));
        bool Column(double x, double y) => layout.Columns.Any(c => Math.Abs(c.X - x) < Near && Math.Abs(c.Y - y) < Near
            && (Math.Abs(c.Top - b.Z) < Near || Math.Abs(c.Bottom - b.Z) < Near));
        var (w, h) = PreDesign.Beam(Run(layout, b), peripheral: sides <= 1, carriesBeams: !Column(b.X1, b.Y1) || !Column(b.X2, b.Y2),
            width: b.WallThickness > 0 ? b.WallThickness : null);
        h = Math.Max(h, AnchorHeight(layout, b, fck));
        if (h > b.Clearance + 1e-9)
        {
            // Sem parede entre os vãos para um pilar (porta ao lado de janela, janela corrida), a viga fica na folga: mais
            // baixa que o pré-dimensionamento pede, para a verificação dizer se passa. Folga menor que a viga mínima: aviso.
            var fit = Math.Floor(b.Clearance / 0.05 + 1e-9) * 0.05;
            var pt = CultureInfo.GetCultureInfo("pt-BR");
            if (fit >= PreDesign.MinBeamHeight - 1e-9)
            {
                warnings?.Add(string.Format(pt, "Viga do {0} entre ({1:0.##}; {2:0.##}) e ({3:0.##}; {4:0.##}) ficou com {5:0} cm, e não os {6:0} cm do pré-dimensionamento, para não descer sobre porta ou janela (folga de {7:0} cm): confira na verificação.",
                    b.Storey, b.X1, b.Y1, b.X2, b.Y2, fit * 100, h * 100, b.Clearance * 100));
                h = fit;
            }
            else
                warnings?.Add(string.Format(pt, "Viga de {0:0} cm do {1} entre ({2:0.##}; {3:0.##}) e ({4:0.##}; {5:0.##}) desce sobre porta ou janela (folga de {6:0} cm).",
                    h * 100, b.Storey, b.X1, b.Y1, b.X2, b.Y2, Math.Max(b.Clearance, 0) * 100));
        }

        return Ret(w, h);
    }

    /// <summary>
    /// Viga que apoia outra (nó sem pilar em que uma viga chega e outra passa reta) fica pelo menos tão alta quanto a que chega,
    /// para as barras de baixo desta passarem por dentro dela (NBR 6118:2023, 18.3.2.4; no Duplex, 4 vigas ficavam sem a
    /// ancoragem verificada por isso), desde que caiba na folga sobre portas e janelas dela.
    /// </summary>
    private static void Carriers(IfcStructureLayout layout, List<IfcProposedBeam> beams, List<string> sections)
    {
        static (double W, double H)? Size(string s) => Regex.Match(s, @"^Ret (\d+)x(\d+)$") is { Success: true } m
            ? (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100, double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 100) : null;
        bool Same(double x1, double y1, double x2, double y2) => Math.Abs(x1 - x2) < Near && Math.Abs(y1 - y2) < Near;
        for (var pass = 0; pass < 5; pass++)
        {
            var changed = false;
            for (var k = 0; k < beams.Count; k++)
                foreach (var (x, y) in new[] { (beams[k].X1, beams[k].Y1), (beams[k].X2, beams[k].Y2) })
                {
                    var z = beams[k].Z;
                    if (layout.Columns.Any(c => Same(c.X, c.Y, x, y) && (Math.Abs(c.Top - z) < Near || Math.Abs(c.Bottom - z) < Near)) || Size(sections[k]) is not { } carried)
                        continue;
                    // as que passam reto pelo nó (as duas metades da viga que apoia)
                    var through = Enumerable.Range(0, beams.Count).Where(j => j != k && Math.Abs(beams[j].Z - z) < Near
                        && (Same(beams[j].X1, beams[j].Y1, x, y) || Same(beams[j].X2, beams[j].Y2, x, y))).ToList();
                    (double X, double Y) Dir(int j) => Same(beams[j].X1, beams[j].Y1, x, y)
                        ? ((beams[j].X2 - x) / beams[j].Length, (beams[j].Y2 - y) / beams[j].Length) : ((beams[j].X1 - x) / beams[j].Length, (beams[j].Y1 - y) / beams[j].Length);
                    var pair = through.SelectMany(i => through.Where(j => j > i && Dir(i) is var a && Dir(j) is var b && a.X * b.X + a.Y * b.Y < -0.999).Select(j => new[] { i, j })).FirstOrDefault();
                    if (pair is null || pair.Contains(k))
                        continue;
                    // as duas metades ficam com a mesma altura, a maior delas e da que se apoia: com alturas diferentes, o
                    // detalhamento tomava a que chega de lado como apoio da metade mais alta (Esplanades, 20 × 35 e 20 × 40)
                    var target = pair.Select(j => Size(sections[j])?.H ?? 0).Append(carried.H).Max();
                    foreach (var j in pair)
                        if (Size(sections[j]) is { } s && s.H < target - 1e-9 && target <= beams[j].Clearance + 1e-9)
                        {
                            sections[j] = Ret(s.W, target);
                            changed = true;
                        }
                }

            if (!changed)
                return;
        }
    }

    /// <summary>
    /// Altura mínima para as barras do pilar ancorarem na viga (m), com a menor barra longitudinal de pilar, φ10 (NBR 6118:2023,
    /// 18.4.2.1), toda aproveitada: no topo do último lance, a barra sobe até as barras de cima da viga e dobra (gancho, 9.4.2.5);
    /// no pilar que nasce na viga, a espera ancora reta da face de cima às barras de baixo. 6,5 cm de cobrimento, estribo e meia
    /// barra de cada lado. A verificação do Duplex reprovava 10 dos 46 pilares por isso com as vigas de 25 cm da cobertura e as de
    /// transição. Zero quando a viga não tem pilar terminando ou nascendo nela.
    /// </summary>
    internal static double AnchorHeight(IfcStructureLayout layout, IfcProposedBeam b, double fck)
    {
        var h = AnchorHeight(layout, b, fck, [(b.X1, b.Y1), (b.X2, b.Y2)]);
        // A verificação conta a ancoragem pela viga mais funda do nó: basta a mais longa das que chegam nele ter a altura. A
        // curta ao lado (batente a 0,9 m do canto, no último pavimento do Esplanades) com 35 cm saía viga-parede (22.4.1);
        // só ela desce, porque a altura também segura a torção das outras curtas (Duplex).
        bool Longest((double X, double Y) e) => !layout.Beams.Any(o => o != b && Math.Abs(o.Z - b.Z) < Near && o.Length > b.Length + 1e-9
            && (Math.Abs(o.X1 - e.X) < Near && Math.Abs(o.Y1 - e.Y) < Near || Math.Abs(o.X2 - e.X) < Near && Math.Abs(o.Y2 - e.Y) < Near));
        // e só se ela deixa de ser viga-parede com a menor viga; mais curta, segue viga-parede e perde a rigidez à torção
        return b.Length < 3 * h && b.Length >= 3 * PreDesign.MinBeamHeight - 1e-9 ? AnchorHeight(layout, b, fck, [.. new[] { (b.X1, b.Y1), (b.X2, b.Y2) }.Where(Longest)]) : h;
    }

    private static double AnchorHeight(IfcStructureLayout layout, IfcProposedBeam b, double fck, (double X, double Y)[] ends)
    {
        bool At(IfcProposedColumn c, double x, double y) => Math.Abs(c.X - x) < Near && Math.Abs(c.Y - y) < Near;
        var topEnd = ends.Any(e => layout.Columns.Any(c => At(c, e.Item1, e.Item2) && Math.Abs(c.Top - b.Z) < Near)
            && !layout.Columns.Any(c => At(c, e.Item1, e.Item2) && Math.Abs(c.Bottom - b.Z) < Near));
        var carries = ends.Any(e => layout.Columns.Any(c => At(c, e.Item1, e.Item2) && Math.Abs(c.Bottom - b.Z) < Near)
            && !layout.Columns.Any(c => At(c, e.Item1, e.Item2) && Math.Abs(c.Top - b.Z) < Near));
        if (!topEnd && !carries)
            return 0;
        var concrete = new ConcreteDesignParameters(fck);
        var lb = carries
            ? Reacao.Codes.Concrete.Detailing.Anchorage.Necessary(0.01, concrete, 1, 1)
            : Reacao.Codes.Concrete.Detailing.Anchorage.Necessary(0.01, concrete, 1, 1, Reacao.Codes.Concrete.Detailing.AnchorageEnd.Hook);
        return Math.Ceiling((lb + 0.065) / 0.05 - 1e-9) * 0.05;
    }

    /// <summary>
    /// Vão que a viga vence de fato (m): ela mais as que seguem retas por pontas sem pilar embaixo, até os pilares. O trecho
    /// curto entre um pilar e o ponto onde chega outra viga é dimensionado pelo vão todo, não pelo próprio comprimento.
    /// </summary>
    private static double Run(IfcStructureLayout layout, IfcProposedBeam b)
    {
        bool Support((double X, double Y) p) => layout.Columns.Any(c => Math.Abs(c.X - p.X) < Near && Math.Abs(c.Y - p.Y) < Near && Math.Abs(c.Top - b.Z) < Near);
        bool At(IfcProposedBeam n, (double X, double Y) p) => Math.Abs(n.Z - b.Z) < Near
            && (Math.Abs(n.X1 - p.X) < Near && Math.Abs(n.Y1 - p.Y) < Near || Math.Abs(n.X2 - p.X) < Near && Math.Abs(n.Y2 - p.Y) < Near);
        var total = b.Length;
        foreach (var (start, other) in new[] { ((b.X1, b.Y1), (b.X2, b.Y2)), ((b.X2, b.Y2), (b.X1, b.Y1)) })
        {
            var (cur, from, prev) = (start, other, b);
            for (var guard = 0; guard < 1000 && !Support(cur); guard++)
            {
                var (dx, dy) = ((cur.Item1 - from.Item1) / prev.Length, (cur.Item2 - from.Item2) / prev.Length);
                var next = layout.Beams.FirstOrDefault(n => n != prev && n.Length > Near && At(n, cur)
                    && (Math.Abs(n.X1 - cur.Item1) < Near && Math.Abs(n.Y1 - cur.Item2) < Near ? ((n.X2 - n.X1) * dx + (n.Y2 - n.Y1) * dy) : ((n.X1 - n.X2) * dx + (n.Y1 - n.Y2) * dy)) / n.Length > 0.999);
                if (next is null)
                    break;
                total += next.Length;
                (from, cur, prev) = (cur, Math.Abs(next.X1 - cur.Item1) < Near && Math.Abs(next.Y1 - cur.Item2) < Near ? (next.X2, next.Y2) : (next.X1, next.Y1), next);
            }
        }

        return total;
    }

    /// <summary>
    /// Para <see cref="IfcStructureLayout.Propose"/>: maior vão de viga cuja altura pré-dimensionada (<see cref="PreDesign.Beam"/>,
    /// viga central que não apoia outra) cabe na folga sobre portas e janelas, para a viga ficar embutida e o pilar a mais ir
    /// para o meio da parede. Vai pela viga central que apoia outra (a razão maior), porque a planta ainda não sabe quais vigas
    /// vão receber outra depois do desbaste dos pilares. Folga abaixo da viga mínima, ou sem abertura: sem limite (vale o vão máximo).
    /// </summary>
    public static double SpanFor(double clearance)
    {
        if (!(clearance >= PreDesign.MinBeamHeight) || double.IsPositiveInfinity(clearance))
            return double.PositiveInfinity;
        var span = 0.5;
        // a maior razão da tabela (central que apoia viga): a viga que acaba recebendo outra não desce mais que a folga
        while (span < 30 && PreDesign.Beam(span + 0.05, peripheral: false, carriesBeams: true).H <= clearance + 1e-9)
            span += 0.05;
        return span;
    }

    /// <summary>
    /// Proposta depois da revisão da arquitetura: só o que mudou entre a estrutura lançada pela planta anterior
    /// (<paramref name="before"/>) e a da nova (<paramref name="after"/>). Sai antes (por <see cref="RemoveOp"/>) o que a planta
    /// nova não tem mais, só se continua no modelo como a proposta anterior o deixou (mesmos nós e mesma seção, ou mesmo
    /// contorno e espessura); entra o que é novo e ainda não está no modelo. Peça que o usuário mudou, moveu ou apagou fica
    /// como está, também a que as duas plantas têm em comum.
    /// </summary>
    public static (IReadOnlyList<ProposalOperation> Operations, IReadOnlyList<(string Storey, string Kind)> Items) Revision(ModelDocument d,
        IfcStructureLayout before, IfcStructureLayout after, IfcStructureChoice choice, bool preSize, bool slabs = true,
        string support = "engaste", ICollection<string>? warnings = null)
    {
        static bool Same3(double[] a, double[] b) => Math.Abs(a[0] - b[0]) < Tol && Math.Abs(a[1] - b[1]) < Tol && Math.Abs(a[2] - b[2]) < Tol;
        static bool SameMember(AddMemberOp a, AddMemberOp b) =>
            (Same3([a.Xi, a.Yi, a.Zi], [b.Xi, b.Yi, b.Zi]) && Same3([a.Xf, a.Yf, a.Zf], [b.Xf, b.Yf, b.Zf]))
            || (Same3([a.Xi, a.Yi, a.Zi], [b.Xf, b.Yf, b.Zf]) && Same3([a.Xf, a.Yf, a.Zf], [b.Xi, b.Yi, b.Zi]));
        static bool SameOutline(IReadOnlyList<double[]> a, IReadOnlyList<double[]> b) => a.Count == b.Count && a.All(p => b.Any(q => Same3(p, q)));

        var empty = new ModelDocument();
        var old = Build(empty, before, choice, preSize, slabs, support).Operations;
        var all = Build(empty, after, choice, preSize, slabs, support, warnings).Operations;
        var (now, nowItems) = Build(d, after, choice, preSize, slabs, support);
        var oldMembers = old.OfType<AddMemberOp>().ToList();
        var oldPlates = old.OfType<PlateOp>().ToList();

        var ops = new List<ProposalOperation>();
        var items = new List<(string, string)>();
        var gone = oldMembers.Where(o => !all.OfType<AddMemberOp>().Any(m => SameMember(o, m)));
        var members = gone.SelectMany(o => d.Members.Values.Where(m => m.Section.Name == o.Secao
            && SameMember(o, o with { Xi = m.Start.X, Yi = m.Start.Y, Zi = m.Start.Z, Xf = m.End.X, Yf = m.End.Y, Zf = m.End.Z }))).Select(m => m.Id).Distinct().ToList();
        var plates = oldPlates.Where(o => !all.OfType<PlateOp>().Any(p => SameOutline(o.Contorno, p.Contorno)))
            .SelectMany(o => d.Plates.Values.Where(p => Math.Abs(p.Thickness - o.Espessura) < 1e-9
                && SameOutline(o.Contorno, [.. p.Outline.Select(v => new[] { v.X, v.Y, v.Z })]))).Select(p => p.Id).Distinct().ToList();
        // a remoção vem antes: a barra nova pode passar pelo lugar da velha (a viga cortada num pilar que mudou de lugar)
        if (members.Count + plates.Count > 0)
        {
            ops.Add(new RemoveOp(members, plates));
            items.Add(("", "remover"));
        }

        var added = new List<AddMemberOp>();
        for (var k = 0; k < now.Count; k++)
        {
            var keep = now[k] switch
            {
                AddMemberOp m => !oldMembers.Any(o => SameMember(o, m)),
                PlateOp p => !oldPlates.Any(o => SameOutline(o.Contorno, p.Contorno)),
                _ => false,
            };
            if (!keep)
                continue;
            ops.Add(now[k]);
            items.Add(nowItems[k]);
            if (now[k] is AddMemberOp am)
                added.Add(am);
        }

        // apoio só no pé dos pilares novos que a proposta nova apoia
        var supported = now.OfType<SetSupportOp>().SelectMany(o => o.Pontos).ToList();
        var bases = added.Where(m => m.Funcao == "pilar").Select(m => m.Zi <= m.Zf ? new[] { m.Xi, m.Yi, m.Zi } : new[] { m.Xf, m.Yf, m.Zf })
            .Where(p => supported.Any(q => Same3(p, q))).ToList();
        if (bases.Count > 0)
        {
            ops.Add(new SetSupportOp(bases, support));
            items.Add((nowItems[now.ToList().FindIndex(o => o is SetSupportOp)].Storey, "apoio"));
        }

        return (ops, items);
    }

    private const double Tol = 0.01;

    /// <summary>
    /// Pilar pela área de influência no topo (parte de cada laje proposta que tem canto nele, pelo número de cantos; sem laje,
    /// metade das vigas que chegam nele em cada direção), pelos pilares acima na mesma prumada e pela posição: canto com até
    /// duas vigas em L, extremidade com três (ou duas alinhadas) e intermediário com quatro ou mais.
    /// </summary>
    /// <summary>
    /// Leiaute da planta com o pilar afastado de porta e janela pela largura real: com pré-dimensionamento de concreto
    /// (<c>Cnn</c>), propõe uma vez com a distância de partida, pré-dimensiona os pilares e propõe de novo com a meia largura
    /// de cada um ao longo da parede (o do mesmo pavimento a menos de 1 m; pilar novo fica com a de partida).
    /// <paramref name="propose"/> recebe a distância ao batente por pavimento e lugar (nula na primeira vez).
    /// </summary>
    public static IfcStructureLayout Layout(Func<Func<string, double, double, double>?, IfcStructureLayout> propose, bool preSize, IfcStructureChoice choice)
    {
        var first = propose(null);
        if (!preSize || Regex.Match(choice.Material, @"^C(\d+)$") is not { Success: true } mf)
            return first;
        var fck = double.Parse(mf.Groups[1].Value, CultureInfo.InvariantCulture);
        var halves = first.Columns.Select(c => (c, ColumnSection(first, c, fck, choice.ThinColumns).Section)).Select(x => (x.c, M: Regex.Match(x.Section, @"^Ret (\d+)x(\d+)$")))
            .Where(x => x.M.Success).Select(x => (x.c.Storey, x.c.X, x.c.Y,
                Half: Math.Max(int.Parse(x.M.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(x.M.Groups[2].Value, CultureInfo.InvariantCulture)) / 200.0)).ToList();
        if (halves.All(h => Math.Abs(h.Half - IfcStructureLayout.DefaultJambHalf) < 0.005))
            return first;
        return propose((storey, x, y) => halves.Where(h => h.Storey == storey && double.Hypot(h.X - x, h.Y - y) < 1.0)
            .OrderBy(h => double.Hypot(h.X - x, h.Y - y)).Select(h => h.Half).DefaultIfEmpty(IfcStructureLayout.DefaultJambHalf).First());
    }

    /// <summary>
    /// Pilar de concreto pela área de influência e pela esbeltez, deitado na parede: o lado maior vai ao longo da viga mais
    /// comprida que chega nele (menos pilar saliente na face da parede), e o lado no sentido de cada viga que termina nele
    /// (apoio de extremidade) tem espaço para as barras de cima dela dobrarem e descerem (gancho de φ10 e 3 cm de
    /// cobrimento, NBR 6118:2023, 9.4.2.5 e 18.3.2.4.1; no Duplex, 6 vigas reprovavam a ancoragem no pilar de 20 cm).
    /// Devolve a seção (b no eixo y local) e o giro, em graus, quando as paredes não seguem X e Y.
    /// </summary>
    /// <summary>Esbeltez de través até a qual o pilar de parede fina (14 a 18 cm) é proposto.</summary>
    public const double ThinSlenderness = 70;

    /// <summary>Lado ao longo da parede do pilar fino no último lance (m).</summary>
    public const double TopThinAlong = 0.5;

    /// <summary>
    /// Altura mínima (m) da viga no topo do último lance de pilar fino (14 a 18 cm): a ancoragem das barras dele no topo conta
    /// pela viga mais funda, e com 45 cm o 16 × 50 do Duplex reprovava.
    /// shortcut: 50 cm conferidos em um pilar do Duplex; trocar pela ancoragem das barras quando a proposta puder detalhar.
    /// </summary>
    public const double TopThinBeam = 0.5;

    /// <summary>
    /// Prumada de cima para baixo: o lance de baixo cobre o de cima, no mesmo giro e com cada lado pelo menos o dele. Cada lance
    /// pela própria carga saía às vezes mais estreito ou girado em relação ao de cima, e a verificação reprova o de baixo
    /// (LANCE_DE_CIMA_MAIOR: parte do de cima sem pilar embaixo; Esplanades, 52 pilares). O pilar de parede fina só fica
    /// sob outro tão fino quanto ele.
    /// </summary>
    private static Dictionary<IfcProposedColumn, (string Section, double? Roll)> Stacked(IfcStructureLayout layout,
        Dictionary<IfcProposedColumn, (string Section, double? Roll)> sections, Func<IfcProposedColumn, (string Section, double? Roll)> wide)
    {
        // (b em y, h em x, ângulo do x local em graus, 0 a 180)
        static (double B, double H, double Angle)? Box((string Section, double? Roll) s) =>
            Regex.Match(s.Section, @"^Ret (\d+)x(\d+)$") is { Success: true } m
                ? (int.Parse(m.Groups[1].Value) / 100.0, int.Parse(m.Groups[2].Value) / 100.0, s.Roll ?? 0) : null;
        foreach (var c in layout.Columns.OrderByDescending(c => c.Bottom))
        {
            var up = layout.Columns.FirstOrDefault(o => Math.Abs(o.Bottom - c.Top) < Near && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near);
            if (up is null || Box(sections[up]) is not { } u || Box(sections[c]) is not { } l)
                continue;
            // pilar de parede fina sob um mais largo: volta ao de 19 cm antes de crescer (não ficava 20 × 30 onde 20 × 20 basta)
            if (Math.Min(l.B, l.H) < 0.19 - 1e-9 && Math.Min(u.B, u.H) > Math.Min(l.B, l.H) + 1e-9 && Box(wide(c)) is { } w)
                (sections[c], l) = (wide(c), w);
            var turn = ((l.Angle - u.Angle) % 180 + 180) % 180;
            // nos eixos do de cima; girado fora de 90°, o lado comprido do de baixo vai com o comprido do de cima
            var (b, h) = turn < 1 || turn > 179 ? (l.B, l.H) : Math.Abs(turn - 90) < 1 ? (l.H, l.B)
                : u.B <= u.H ? (Math.Min(l.B, l.H), Math.Max(l.B, l.H)) : (Math.Max(l.B, l.H), Math.Min(l.B, l.H));
            var aligned = turn < 1 || turn > 179 || Math.Abs(turn - 90) < 1;
            if (aligned && b >= u.B - 1e-9 && h >= u.H - 1e-9)
                continue;
            sections[c] = (Ret(Math.Max(b, u.B), Math.Max(h, u.H)), sections[up].Roll);
        }

        return sections;
    }

    /// <summary>Lance de pilar até esta altura (m) é arranque curto e parte de 25 × 40 (ver <see cref="ColumnSection"/>).</summary>
    private const double ShortLift = 1.5;

    private static (string Section, double? Roll) ColumnSection(IfcStructureLayout layout, IfcProposedColumn c, double fck, bool thin = true)
    {
        var (area, above, position) = Influence(layout, c);
        // esbeltez: λ = 3,46·ℓ/b até MaxColumnSlenderness, com ℓ a altura do lance
        var slender = Math.Ceiling(3.46 * (c.Top - c.Bottom) / MaxColumnSlenderness / 0.05 - 1e-9) * 0.05;
        // a esbeltez só manda quando a seção pela carga sai mais fina que ela (senão a seção alongava à toa)
        var (w, h) = PreDesign.Column(area, above, fck, position);
        if (Math.Min(w, h) < slender - 1e-9)
            (w, h) = PreDesign.Column(area, above, fck, position, width: slender);
        // Arranque curto (do bloco ao baldrame, 1,20 m no Esplanades): rígido, atrai o momento do pórtico, e o 20 × 20 saía com
        // φ25 e φ32 que não ancoravam no topo (10 dos 13 pilares reprovados); a procura da menor seção pedia 20 × 25 a 25 × 25.
        // shortcut: 25 × 40 medido no Esplanades (25 × 30 deixava 10 pilares reprovados, 25 × 40 deixa 6); trocar pela menor seção da verificação quando a proposta calcular.
        if (c.Top - c.Bottom <= ShortLift + 1e-9)
            (w, h) = (Math.Max(Math.Min(w, h), 0.25), Math.Max(Math.Max(w, h), 0.40));
        var (across, along) = (Math.Min(w, h), Math.Max(w, h));

        // vigas no topo do lance, com a direção saindo do pilar
        var beams = layout.Beams.Where(b => Math.Abs(b.Z - c.Top) < Near && b.Length > Near).Select(b =>
            Math.Abs(b.X1 - c.X) < Near && Math.Abs(b.Y1 - c.Y) < Near ? (B: b, Dx: (b.X2 - b.X1) / b.Length, Dy: (b.Y2 - b.Y1) / b.Length)
            : Math.Abs(b.X2 - c.X) < Near && Math.Abs(b.Y2 - c.Y) < Near ? (B: b, Dx: (b.X1 - b.X2) / b.Length, Dy: (b.Y1 - b.Y2) / b.Length)
            : (B: (IfcProposedBeam?)null, Dx: 0.0, Dy: 0.0)).Where(x => x.B is not null).ToList();
        if (beams.Count == 0)
            return (Ret(w, h), null);
        var main = beams.MaxBy(x => x.B!.Length);
        var theta = Math.Atan2(main.Dy, main.Dx);
        // pilar que nasce em viga: deitado nela, para as esperas caberem na largura dela (o lado de través fica o menor)
        var seated = false;
        if (!layout.Columns.Any(o => Math.Abs(o.Top - c.Bottom) < Near && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near)
            && layout.Beams.FirstOrDefault(b => Math.Abs(b.Z - c.Bottom) < Near && OnOutline([(b.X1, b.Y1), (b.X2, b.Y2)], (c.X, c.Y))) is { } seat)
            (theta, seated) = (Math.Atan2(seat.Y2 - seat.Y1, seat.X2 - seat.X1), true);
        // Parede fina reta (abaixo de 19 cm, todas as vigas do topo na mesma linha; no encontro em T ou L o lado comprido
        // sairia da parede que cruza): pilar embutido, com a espessura dela (14 cm no mínimo) de través e γn nos esforços
        // (13.2.3, Tabela 13.1); a área pela carga cresce por γn, nunca abaixo de 360 cm². No topo do último lance a viga da
        // parede fina cresce até a espessura dele (Build), para as barras do pilar dobrarem dentro dela.
        // shortcut: λ de través até 70, e não os 90 da norma: no Duplex o 14 × 40 com λ 77 (lance de 3,1 m) não coube as barras;
        // subir quando a proposta puder rodar a verificação do pilar.
        var wall = beams.Max(x => x.B!.WallThickness);
        var straight = beams.All(x => Math.Abs(x.Dx * main.Dx + x.Dy * main.Dy) > 0.999);
        if (thin && straight && wall > 0 && wall < 0.19 - 1e-9 && !seated)
        {
            var t = Math.Max(Math.Max(0.14, Math.Ceiling(wall * 100 - 1e-9) / 100), Math.Ceiling(3.46 * (c.Top - c.Bottom) / ThinSlenderness * 100 - 1e-9) / 100);
            if (t < 0.19 - 1e-9)
            {
                var need = Math.Max(0.036, PreDesign.ColumnArea(area, above, fck, position) * Reacao.Codes.Concrete.Columns.ColumnSecondOrder.GammaN(t));
                (across, along) = (t, Math.Max(Math.Ceiling(need / t / 0.05 - 1e-9) * 0.05, t));
                // último lance: o momento do pórtico no topo pede barras grossas no 14 × 30 (φ16, ℓb de 60 cm) que não ancoram
                // na viga de 45 cm; com 50 cm ao longo da parede elas afinam e passam (casa de teste, 0,72; no Duplex um de 16 × 50
                // ainda fica em 1,14, como o 20 × 20 que estava lá, e o Conferir seções resolve)
                // shortcut: 50 cm medidos em dois modelos; trocar pela ancoragem das barras quando a proposta puder detalhar.
                if (!layout.Columns.Any(o => Math.Abs(o.Bottom - c.Top) < Near && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near))
                    along = Math.Max(along, TopThinAlong);
            }
        }

        var hook = Math.Ceiling((Reacao.Codes.Concrete.Detailing.Anchorage.Necessary(0.01, new ConcreteDesignParameters(fck), 1, 1,
            Reacao.Codes.Concrete.Detailing.AnchorageEnd.Hook) + 0.05) / 0.05 - 1e-9) * 0.05;
        foreach (var x in beams.Where(x => !beams.Any(o => o.Dx * x.Dx + o.Dy * x.Dy < -0.999)))
        {
            var parallel = Math.Abs(x.Dx * Math.Cos(theta) + x.Dy * Math.Sin(theta)) > 0.707;
            if (parallel || seated)
                along = Math.Max(along, hook);
            else
                across = Math.Max(across, hook);
        }

        if (across > along)
            (across, along, theta) = (along, across, theta + Math.PI / 2);
        // com giro zero, b fica em Y e h em X (eixos locais do pilar)
        var deg = ((theta * 180 / Math.PI) % 180 + 180) % 180;
        if (deg < 1 || deg > 179)
            return (Ret(across, along), null);
        if (Math.Abs(deg - 90) < 1)
            return (Ret(along, across), null);
        return (Ret(across, along), Math.Round(deg, 2));
    }

    /// <summary>
    /// Perfis H laminados (Gerdau W de mesa larga e HP) por massa, candidatos a pilar de aço, a partir de 200 mm de altura: o
    /// W 150 passava na carga axial e reprovava à flexo-compressão com as vigas chegando (Clínica).
    /// </summary>
    private static readonly Lazy<IReadOnlyList<Reacao.Catalogs.Profiles.CatalogProfile>> SteelColumns = new(() =>
        Reacao.Catalogs.Profiles.ProfileCatalogs.Gerdau.Profiles
            .Where(p => p.Properties.Height >= 0.195 && (p.Designation.StartsWith("HP ", StringComparison.Ordinal)
                || (p.Designation.StartsWith("W ", StringComparison.Ordinal) && p["bf"] >= 0.9 * p["d"])))
            .OrderBy(p => p.MassPerMeter).ToList());

    /// <summary>Perfis I laminados (Gerdau W de mesa estreita) por massa, candidatos a viga de aço.</summary>
    private static readonly Lazy<IReadOnlyList<Reacao.Catalogs.Profiles.CatalogProfile>> SteelBeams = new(() =>
        Reacao.Catalogs.Profiles.ProfileCatalogs.Gerdau.Profiles
            .Where(p => p.Designation.StartsWith("W ", StringComparison.Ordinal) && p["bf"] < 0.9 * p["d"])
            .OrderBy(p => p.MassPerMeter).ToList());

    /// <summary>
    /// Viga de aço: a de partida (<see cref="IfcStructureChoice.Steel"/>) quando ela vence o vão até os pilares com altura de
    /// pelo menos vão/20 e L/r do eixo fraco até <see cref="MaxSteelSlenderness"/> (a viga do pórtico recebe compressão e
    /// reprovava pelo limite de 200 da NBR 8800:2024, 5.2.8.1); senão, o perfil I mais leve que atende os dois.
    /// </summary>
    internal static string SteelBeam(IfcStructureLayout layout, IfcProposedBeam b)
    {
        var span = Run(layout, b);
        if (double.IsInfinity(span))
            span = b.Length;
        bool Fits(Reacao.Catalogs.Profiles.CatalogProfile p) =>
            p.Properties.Height >= span / 20 - 1e-9 && span / Math.Sqrt(Math.Min(p.Properties.Ix, p.Properties.Iy) / p.Properties.Area) <= MaxSteelSlenderness;
        var start = Reacao.Catalogs.Profiles.ProfileCatalogs.Gerdau.Find(IfcStructureChoice.Steel.Beam);
        return Fits(start) ? start.Designation : SteelBeams.Value.FirstOrDefault(Fits)?.Designation ?? SteelBeams.Value[^1].Designation;
    }

    /// <summary>Esbeltez máxima do pilar de aço proposto (L/r com K = 1): folga sobre o limite de 200 da NBR 8800:2024, 5.2.8.1.</summary>
    public const double MaxSteelSlenderness = 150;

    /// <summary>
    /// Pilar de aço: o perfil H mais leve com L/r ≤ <see cref="MaxSteelSlenderness"/> (K = 1, r do eixo fraco) e
    /// χ·A·fy/1,10 ≥ γcorr·Nd (NBR 8800:2024, 5.3.2 e 5.3.3, Q = 1; fy = 345 MPa do A572 Grau 50, E = 200 GPa), com Nd e
    /// γcorr pela área de influência como no pilar de concreto (<see cref="PreDesign.Column"/>).
    /// </summary>
    internal static string SteelColumn(IfcStructureLayout layout, IfcProposedColumn c)
    {
        var (area, above, position) = Influence(layout, c);
        var nd = 1.4 * area * (12 * (above + 0.7) + 1.5);
        var gamma = position switch { ColumnPosition.Corner => 3.4, ColumnPosition.Edge => 2.2, _ => 1.4 };
        var length = c.Top - c.Bottom;
        const double fy = 345_000, e = 200e6;
        foreach (var p in SteelColumns.Value)
        {
            var props = p.Properties;
            var r = Math.Sqrt(Math.Min(props.Ix, props.Iy) / props.Area);
            var lambda = length / r;
            if (lambda > MaxSteelSlenderness)
                continue;
            var l0 = lambda / Math.PI * Math.Sqrt(fy / e);
            var chi = l0 <= 1.5 ? Math.Pow(0.658, l0 * l0) : 0.877 / (l0 * l0);
            if (chi * props.Area * fy / 1.10 >= gamma * nd)
                return p.Designation;
        }

        return SteelColumns.Value[^1].Designation;
    }

    private static (double Area, int Above, ColumnPosition Position) Influence(IfcStructureLayout layout, IfcProposedColumn c)
    {
        bool At(double x, double y) => Math.Abs(x - c.X) < Near && Math.Abs(y - c.Y) < Near;
        var beams = layout.Beams.Where(b => Math.Abs(b.Z - c.Top) < Near && (At(b.X1, b.Y1) || At(b.X2, b.Y2))).ToList();
        // cada laje reparte a área entre os pilares do contorno dela (não entre os cantos: canto sem pilar é viga em viga)
        bool Pillar((double X, double Y) p) => layout.Columns.Any(o => Math.Abs(o.X - p.X) < Near && Math.Abs(o.Y - p.Y) < Near && Math.Abs(o.Top - c.Top) < Near);
        var area = layout.Slabs.Where(s => Math.Abs(s.Z - c.Top) < Near && s.Outline.Any(p => At(p.X, p.Y)))
            .Sum(s => Area(s.Outline) / Math.Max(1, s.Outline.Count(Pillar)));
        if (!(area > 0))
        {
            var half = beams.Sum(b => b.Length / 2) / 2;
            area = Math.Max(half * half, 1.0);
        }

        var directions = beams.Select(b => At(b.X1, b.Y1) ? Math.Atan2(b.Y2 - b.Y1, b.X2 - b.X1) : Math.Atan2(b.Y1 - b.Y2, b.X1 - b.X2)).ToList();
        var position = directions.Count >= 4 ? ColumnPosition.Interior
            : directions.Count == 3 || (directions.Count == 2 && Math.Abs(Math.Abs(directions[0] - directions[1]) - Math.PI) < 0.1) ? ColumnPosition.Edge
            : ColumnPosition.Corner;
        var above = layout.Columns.Count(o => o != c && Math.Abs(o.X - c.X) < Near && Math.Abs(o.Y - c.Y) < Near && o.Bottom >= c.Top - Near);
        return (area, above, position);
    }

    /// <summary>
    /// Viga partida onde nasce um pilar no meio dela (pilar de cima que não cai sobre outro): sem o nó, o pilar ficava solto
    /// em cima da viga.
    /// </summary>
    private static IEnumerable<IfcProposedBeam> Split(IfcStructureLayout layout, IfcProposedBeam b)
    {
        var (dx, dy) = (b.X2 - b.X1, b.Y2 - b.Y1);
        var len = b.Length;
        // o corte vai no pé do pilar, não na projeção dele no eixo: a uns milímetros dali sairiam dois nós e o pilar solto
        var cuts = layout.Columns.Where(c => Math.Abs(c.Bottom - b.Z) < Near)
            .Select(c => (T: ((c.X - b.X1) * dx + (c.Y - b.Y1) * dy) / (len * len), c.X, c.Y))
            .Where(p => p.T * len > Near && (1 - p.T) * len > Near
                && double.Hypot(b.X1 + p.T * dx - p.X, b.Y1 + p.T * dy - p.Y) < Near)
            .DistinctBy(p => (Math.Round(p.X, 3), Math.Round(p.Y, 3))).OrderBy(p => p.T).ToList();
        var (x0, y0) = (b.X1, b.Y1);
        foreach (var (_, x, y) in cuts.Append((1.0, b.X2, b.Y2)))
        {
            yield return b with { X1 = x0, Y1 = y0, X2 = x, Y2 = y };
            (x0, y0) = (x, y);
        }
    }

    private static bool OnOutline(IReadOnlyList<(double X, double Y)> outline, (double X, double Y) p)
    {
        for (var i = 0; i < outline.Count; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var len2 = dx * dx + dy * dy;
            if (len2 <= 0)
                continue;
            var t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
            if (double.Hypot(a.X + t * dx - p.X, a.Y + t * dy - p.Y) < Near)
                return true;
        }

        return false;
    }

    private static double Area(IReadOnlyList<(double X, double Y)> o) =>
        Math.Abs(Enumerable.Range(0, o.Count).Sum(i => o[i].X * o[(i + 1) % o.Count].Y - o[(i + 1) % o.Count].X * o[i].Y)) / 2;
}
