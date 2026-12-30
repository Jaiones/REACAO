using System.Globalization;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

// Furos na alma da viga (NBR 6118:2023, 13.2.5.1 e 21.3): a dispensa e, sem ela, os dois banzos ao lado da abertura.
public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Furos na alma (formato 47) pela 13.2.5.1: distância mínima à face (5 cm e 2·c, obrigatória) e as condições a, b e
    /// c que dispensam a verificação da seção remanescente. Furo que não cumpre a distância reprova; furo dispensado
    /// atende; nos outros a seção remanescente é verificada por <see cref="Chords"/>, e a que sai do alcance dela fica com
    /// a pendência FURO_SECAO_REMANESCENTE. A zona tracionada vem do sinal do maior momento na seção do furo e da linha
    /// neutra no limite de 14.6.4.3. shortcut: distância ao apoio medida do nó, e não da face
    /// do pilar; a condição d (armadura não cortada) fica com quem detalha, como em <see cref="BeamHoles.Check"/>.
    /// </summary>
    private static List<MemberCheck> WebHoles(Member m, double b, double h, ConcreteDesignParameters concrete, ConcreteCriteria criteria,
        List<(string Combination, SectionForces F)> stations, IDesignForces forces, List<CriteriaIssue> notes, Func<IReadOnlyList<OpeningSteel>> drawn)
    {
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var holes = m.WebOpenings.OrderBy(o => o.Position).ToList();
        var face = Math.Max(0.05, 2 * cover);
        var checks = new List<MemberCheck>();
        var pending = new List<string>();
        foreach (var o in holes)
        {
            var (r, at, toFace, toSupport, why) = Hole(m, o, b, h, cover, concrete, stations);
            var u = toFace > 0 ? face / toFace : double.PositiveInfinity;
            // A distância à face sai sempre como verificação (assim não fica a nota genérica de furo não verificado).
            checks.Add(new MemberCheck("FURO.nbr6118", $"Furo na alma em x = {o.Position:0.##} m", Norm with { Item = "13.2.5.1" }, at.Combination, o.Position, u,
                    Step("FURO.nbr6118", r.Allowed && r.Exempt ? "Furo dispensado da verificação da seção remanescente" : "Distância do furo à face", "dface ≥ máx(5 cm; 2·c)", u,
                        Sym("dface", toFace, "m", "da borda do furo à face mais próxima"), Sym("c", cover, "m", "cobrimento nominal"),
                        Sym("ϕfuro", Math.Max(o.Width, o.Height), "m", "maior medida do furo"), Sym("dapoio", toSupport, "m", "do furo ao nó do apoio")))
                { Forces = at.F });
            if (!r.Allowed || r.Exempt)
                continue;
            if (why is not null)
            {
                pending.Add($"x = {o.Position:0.##} m (falha {string.Join(", ", r.Failed)}; {why})");
                continue;
            }

            var (check, steel, _) = Chords(m, o, b, h, cover, concrete, criteria, stations, forces, drawn().FirstOrDefault(p => p.Opening == o));
            checks.Add(check);
            notes.Add(steel);
        }

        if (pending.Count > 0)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "FURO_SECAO_REMANESCENTE",
                $"Furo(s) na alma sem a dispensa da 13.2.5.1 ({string.Join("; ", pending)}): a seção remanescente não foi verificada."));
        return checks;
    }

    // A dispensa de um furo, a seção que a decide, as distâncias e, se for o caso, por que a conta dos banzos não vale para ele.
    private static (BeamHoleResult Result, (string Combination, SectionForces F) At, double ToFace, double ToSupport, string? Why) Hole(Member m, MemberWebOpening o,
        double b, double h, double cover, ConcreteDesignParameters concrete, List<(string Combination, SectionForces F)> stations)
    {
        var gap = m.WebOpenings.Where(n => !ReferenceEquals(n, o)).Select(n => Math.Abs(n.Position - o.Position) - (n.Width + o.Width) / 2)
            .DefaultIfEmpty(double.PositiveInfinity).Min();
        var x = stations.MinBy(s => Math.Abs(s.F.X - o.Position)).F.X;
        var at = stations.Where(s => Math.Abs(s.F.X - x) < 1e-9).MaxBy(s => Math.Abs(s.F.My));
        // Zona tracionada: o furo inteiro abaixo da linha neutra, tomada no limite de ductilidade x = 0,45·d (14.6.4.3),
        // o maior x da viga; My positivo traciona a face de baixo e Offset positivo sobe. Furo no eixo cabe quando a
        // borda de cima dele fica a 0,45·d ou mais da face comprimida.
        var d = h - cover - 0.015;
        var fromCompressed = h / 2 - (at.F.My >= 0 ? o.Offset : -o.Offset) - o.Height / 2;
        var tension = fromCompressed >= 0.45 * d - 1e-9;
        var toFace = Math.Max(h / 2 - Math.Abs(o.Offset) - o.Height / 2, 0);
        var toSupport = Math.Max(Math.Min(o.Position, m.Length - o.Position) - o.Width / 2, 0);
        var r = BeamHoles.Check(new BeamHole(Math.Max(o.Width, o.Height), toFace, toSupport, Math.Max(gap, 1e-9), tension), h, cover);
        return (r, at, toFace, toSupport, r.Allowed && !r.Exempt ? OutOfReach(o, b, h, cover, toSupport, gap, concrete, stations) : null);
    }

    /// <summary>Altura do banzo de cima e do de baixo, e a distância do centro das barras às faces deles.</summary>
    private static (double Top, double Bottom, double Edge) ChordSizes(MemberWebOpening o, double h, double cover) =>
        (h / 2 - o.Offset - o.Height / 2, h / 2 + o.Offset - o.Height / 2, cover + 0.01);

    // Por que a conta dos banzos não vale para a abertura; nulo quando vale. Perto do apoio e entre aberturas próximas a biela
    // da viga não se forma ao lado dela; banzo com λ > 35 pediria 2ª ordem (15.8.2).
    private static string? OutOfReach(MemberWebOpening o, double b, double h, double cover, double toSupport, double gap,
        ConcreteDesignParameters concrete, List<(string Combination, SectionForces F)> stations)
    {
        var (top, bottom, edge) = ChordSizes(o, h, cover);
        var thin = Math.Min(top, bottom);
        var near = stations.Where(s => Math.Abs(s.F.X - o.Position) <= o.Width / 2 + h).DefaultIfEmpty(stations.MinBy(s => Math.Abs(s.F.X - o.Position))).ToList();
        return toSupport < h - 1e-9 ? "a menos de uma altura da viga do nó da ponta"
            : gap < h - 1e-9 ? "a menos de uma altura da viga de outro furo"
            : thin < 2 * edge + 0.02 - 1e-9 ? $"banzo de {thin * 100:0.#} cm, sem altura para barras nas duas faces"
            : o.Width * Math.Sqrt(12) > 35 * thin ? $"banzo de {thin * 100:0.#} cm esbelto para o comprimento da abertura"
            : near.Max(s => Math.Abs(s.F.T)) > BeamTorsion.Threshold(b, h, concrete) ? "com torção na viga"
            : near.Max(s => Math.Abs(s.F.Mz)) > 0.05 * Math.Max(stations.Max(s => Math.Abs(s.F.My)), 1e-9) ? "com flexão lateral na viga"
            : null;
    }

    /// <summary>
    /// Abertura grande pela 21.3: ao lado dela a viga trabalha como quadro, com o momento num binário entre os eixos dos
    /// banzos, a cortante repartida entre eles e momento V·a/2 nas pontas de cada um (Silva e Giongo, 2000, p. 166 a 169). O
    /// banzo comprimido é dimensionado para a cortante toda e o tracionado para a parte da rigidez da seção bruta, a favor da
    /// segurança: a soma passa de V. Ao lado da abertura, estribos para 2·V, como na treliça de Cook e Mitchell do Exemplo 6.3
    /// do livro. A mesa da viga T e L não conta. <paramref name="drawn"/>: as barras da abertura no detalhamento (<see cref="OpeningBars"/>); sem elas, as áreas
    /// saem na nota FURO_ARMADURA, para armar à mão.
    /// </summary>
    private static (MemberCheck Check, CriteriaIssue Steel, (Chord Upper, Chord Lower, double Hang) Need) Chords(Member m, MemberWebOpening o, double b, double h, double cover,
        ConcreteDesignParameters concrete, ConcreteCriteria criteria, List<(string Combination, SectionForces F)> stations, IDesignForces forces, OpeningSteel? drawn = null)
    {
        var (top, bottom, edge) = ChordSizes(o, h, cover);
        var lever = o.Height + (top + bottom) / 2;
        var (from, to) = (o.Position - o.Width / 2, o.Position + o.Width / 2);
        var upper = new Chord(b, top, edge, concrete, criteria.StrutAngle);
        var lower = new Chord(b, bottom, edge, concrete, criteria.StrutAngle);
        double Inertia(Chord c) => Math.Pow(c.Height, 3) / (Math.Pow(top, 3) + Math.Pow(bottom, 3));

        (double U, string Combination, SectionForces F, double Top, double Bottom) worst = (-1, "", stations[0].F, 0, 0);
        var shear = 0.0;
        foreach (var group in stations.GroupBy(s => s.Combination))
        {
            var line = group.Select(s => s.F).OrderBy(f => f.X).ToList();
            var middle = ForcesIn(line, m.Id, group.Key, o.Position, forces);
            var v = line.Where(f => f.X > from && f.X < to).Append(ForcesIn(line, m.Id, group.Key, from, forces)).Append(ForcesIn(line, m.Id, group.Key, to, forces))
                .Append(middle).Max(f => Math.Abs(f.Vz));
            // Tração positiva; o momento positivo traciona o banzo de baixo.
            var down = (middle.My + middle.N * (h - top) / 2) / lever;
            var up = middle.N - down;
            var u = Math.Max(upper.Add(up, up > 0 && down < 0 ? v * Inertia(upper) : v, o.Width), lower.Add(down, down > 0 && up < 0 ? v * Inertia(lower) : v, o.Width));
            shear = Math.Max(shear, v);
            if (u > worst.U)
                worst = (u, group.Key, middle, up, down);
        }

        var hang = 2 * shear / Nbr6118.Fyd(500_000);
        var norm = Norm with { Item = "13.2.5.1 e 21.3" };
        var ratio = Math.Max(worst.U, Math.Max(upper.Ratio, lower.Ratio));
        var check = new MemberCheck("FURO_BANZOS.nbr6118", $"Banzos da abertura em x = {o.Position:0.##} m", norm, worst.Combination, o.Position, ratio,
            Step("FURO_BANZOS.nbr6118", "Banzos da abertura como quadro", "VSd ≤ VRd2 e As,tot ≤ 0,04·Ac em cada banzo", ratio,
                Sym("Md", worst.F.My, "kN·m", "momento da viga no meio da abertura"), Sym("Vd", shear, "kN", "maior cortante na abertura"), Sym("a", o.Width, "m", "comprimento da abertura"),
                Sym("z", lever, "m", "entre os eixos dos banzos"), Sym("Nsup", worst.Top, "kN", "normal no banzo de cima, tração positiva"), Sym("Ninf", worst.Bottom, "kN", "normal no banzo de baixo, tração positiva"),
                Sym("hsup", top, "m", "altura do banzo de cima"), Sym("As,sup", upper.Face * 1e4, "cm²", "em cada face do banzo de cima"), Sym("Asw,sup/s", upper.Hoops * 1e4, "cm²/m", "estribos do banzo de cima"),
                Sym("hinf", bottom, "m", "altura do banzo de baixo"), Sym("As,inf", lower.Face * 1e4, "cm²", "em cada face do banzo de baixo"), Sym("Asw,inf/s", lower.Hoops * 1e4, "cm²/m", "estribos do banzo de baixo"),
                Sym("As,susp", hang * 1e4, "cm²", "estribos de cada lado da abertura, 2·Vd/fyd"))) { Forces = worst.F };
        string Bars(string name, Chord c) => string.Create(PtBr, $"no banzo de {name} ({c.Height * 100:0.#} cm), {c.Face * 1e4:0.0#} cm² em cada face e estribos de {c.Hoops * 1e4:0.0#} cm²/m");
        var note = drawn is not null ? new CriteriaIssue(CriteriaIssueKind.Note, "FURO_FLECHA", string.Create(PtBr,
            $"Abertura em x = {o.Position:0.##} m com as barras no detalhamento{(drawn.Corner > 0 ? "" : ", menos as inclinadas dos cantos, que não cabem no banzo")}. A flecha é a da viga sem a abertura."), norm)
            : new CriteriaIssue(CriteriaIssueKind.Note, "FURO_ARMADURA", string.Create(PtBr,
            $"Abertura em x = {o.Position:0.##} m ({o.Width * 100:0.#} × {o.Height * 100:0.#} cm) verificada, mas as barras dela não cabem no detalhamento automático. Arme à mão: {Bars("cima", upper)}; {Bars("baixo", lower)}, já com a flexão da viga; de cada lado, {hang * 1e4:0.0#} cm² de estribos da altura da viga em {h / 3 * 100:0} cm; e barras inclinadas nos cantos. Passe as barras dos banzos além da abertura pela altura do banzo mais a ancoragem. A flecha é a da viga sem a abertura."), norm);
        return (check, note, (upper, lower, hang));
    }

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    // Esforços fora das seções calculadas; em forças de tabela, interpolados entre as duas vizinhas.
    private static SectionForces ForcesIn(List<SectionForces> line, int member, string combination, double x, IDesignForces forces)
    {
        if (forces.ForcesAt(member, combination, x) is { } exact)
            return exact;
        var (p, q) = (line.LastOrDefault(f => f.X <= x) ?? line[0], line.FirstOrDefault(f => f.X >= x) ?? line[^1]);
        var t = q.X - p.X > 1e-9 ? (x - p.X) / (q.X - p.X) : 0;
        double At(Func<SectionForces, double> of) => of(p) + t * (of(q) - of(p));
        return p with { X = x, N = At(f => f.N), Vz = At(f => f.Vz), My = At(f => f.My) };
    }

    // Um banzo da abertura: guarda a armadura que cobre todas as combinações, igual nas duas faces porque o momento inverte de uma ponta à outra.
    private sealed class Chord(double b, double height, double edge, ConcreteDesignParameters concrete, double? strutAngle)
    {
        private readonly double _most = 0.02 * b * height; // 4 % de Ac nas duas faces (17.3.5.2)
        private RectangularColumnSection? _section; // com a Face atual

        public double Height => height;
        public double Face { get; private set; } = RectangularBeamFlexure.MinimumSteel(b, height, height - edge, concrete, Nbr6118.Fyd(500_000));
        public double Hoops { get; private set; }
        public double Ratio => Face / _most;

        /// <summary>Maior VSd/VRd2, que limita o passo dos estribos (18.3.3.2).</summary>
        public double Strut { get; private set; }

        /// <summary>Área por face com o centro das barras a outra distância da face: o binário entre elas encurta.</summary>
        public double FaceAt(double at) => Face * (height - 2 * edge) / Math.Max(height - edge - at, 0.02);

        public double HoopsAt(double at) => Hoops * Math.Max(1, (height - edge) / Math.Max(height - at, 0.02));

        /// <summary>Junta uma combinação (normal, tração positiva, e cortante) e devolve o aproveitamento dela sem contar a armadura das outras.</summary>
        public double Add(double n, double v, double opening)
        {
            var moment = v * opening / 2;
            var shear = BeamShear.Design(b, height - edge, v, concrete, strutAngle, BeamShear.FullTension(n, moment, b, height, height / 2 - edge, concrete) ? v : 0);
            Hoops = Math.Max(Hoops, shear.AswPerS);
            var strut = v / shear.VRd2;
            Strut = Math.Max(Strut, strut);
            if (n >= 0)
            {
                var flex = BeamBend(new SectionForces(0, n, 0, 0, 0, moment, 0), b, height, null, edge, edge, concrete);
                var face = Math.Max(flex.As, flex.AsCompression);
                (Face, _section) = (Math.Max(Face, face), null);
                return Math.Max(strut, flex.ExceedsMaximum ? Math.Max(face / _most, 1.01) : face / _most);
            }

            // Flexo-compressão com o momento mínimo de 11.3.3.4.3.
            moment = Math.Max(moment, -n * (0.015 + 0.03 * height));
            double Use(RectangularColumnSection section) => section.Utilization(-n, moment, 0);
            if (Use(_section ??= Section(Face)) <= 1)
                return Math.Max(strut, Face / _most);
            var full = Use(Section(_most));
            if (full > 1)
            {
                (Face, _section) = (Math.Max(Face, _most), null);
                return Math.Max(strut, full);
            }

            var (low, high) = (Math.Min(Face, _most), _most);
            for (var i = 0; i < 20; i++)
                if ((low + high) / 2 is var middle && Use(Section(middle)) <= 1)
                    high = middle;
                else
                    low = middle;
            (Face, _section) = (high, null);
            return Math.Max(strut, high / _most);
        }

        private RectangularColumnSection Section(double face)
        {
            var (x, y) = (b / 2 - Math.Min(edge, b / 4), height / 2 - edge);
            return new(b, height, [new(-x, -y, face / 2), new(x, -y, face / 2), new(-x, y, face / 2), new(x, y, face / 2)], concrete);
        }
    }
}
