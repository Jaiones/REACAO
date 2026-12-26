namespace Reacao.Interop.Revit;

/// <summary>Função da peça na estrutura metálica; a marca começa pela sigla dela.</summary>
public enum RevitSteelRole
{
    Column,
    Beam,
    TopChord,
    BottomChord,
    Vertical,
    Diagonal,
    Purlin,
    SagRod,
    FlyBrace,
    Bracing,
}

/// <summary>Barra de aço como a folha a vê: o eixo, em metros, e o que diz a função dela.</summary>
/// <param name="Rod">Barra redonda, que serve de corrente ou de contraventamento.</param>
public sealed record RevitSteelBar(int Id, RevitBarKind Kind, RevitPoint Start, RevitPoint End, string Section, bool Purlin = false, bool Rod = false)
{
    public double Length => Start.DistanceTo(End);
}

/// <summary>Treliça desenhada uma vez para todas as iguais.</summary>
/// <param name="Mark">TS1, TS2… nas que recebem terças; VT1… nas outras.</param>
/// <param name="Bars">Peças da que se desenha.</param>
/// <param name="Equal">Peças de cada uma das iguais, com ela mesma na frente.</param>
public sealed record RevitSteelTruss(string Mark, IReadOnlyList<int> Bars, IReadOnlyList<IReadOnlyList<int>> Equal);

/// <summary>Funções, marcas e treliças da estrutura metálica, pela geometria dos eixos.</summary>
public sealed record RevitSteelPieces(IReadOnlyDictionary<int, RevitSteelRole> Roles, IReadOnlyDictionary<int, string> Marks, IReadOnlyList<RevitSteelTruss> Trusses)
{
    /// <summary>Distância (m) em que a ponta de uma barra está no eixo de outra.</summary>
    private const double Near = 0.02;

    /// <summary>Diferença (m) de comprimento até a qual duas peças do mesmo perfil levam a mesma marca.</summary>
    private const double Same = 0.001;

    public static string CodeOf(RevitSteelRole role) => role switch
    {
        RevitSteelRole.Column => "P",
        RevitSteelRole.Beam => "V",
        RevitSteelRole.TopChord => "BS",
        RevitSteelRole.BottomChord => "BI",
        RevitSteelRole.Vertical => "M",
        RevitSteelRole.Diagonal => "D",
        RevitSteelRole.Purlin => "TR",
        RevitSteelRole.SagRod => "AG",
        RevitSteelRole.FlyBrace => "MF",
        _ => "CV",
    };

    public static string NameOf(RevitSteelRole role) => role switch
    {
        RevitSteelRole.Column => "Pilar",
        RevitSteelRole.Beam => "Viga",
        RevitSteelRole.TopChord => "Banzo superior",
        RevitSteelRole.BottomChord => "Banzo inferior",
        RevitSteelRole.Vertical => "Montante",
        RevitSteelRole.Diagonal => "Diagonal",
        RevitSteelRole.Purlin => "Terça",
        RevitSteelRole.SagRod => "Corrente",
        RevitSteelRole.FlyBrace => "Mão-francesa",
        _ => "Contraventamento",
    };

    public static RevitSteelPieces Of(IReadOnlyList<RevitSteelBar> bars)
    {
        ArgumentNullException.ThrowIfNull(bars);
        // shortcut: cada ponta varre todas as barras; passar para uma grade se a folha de um prédio com dezenas de milhares ficar lenta.
        var ends = bars.ToDictionary(b => b.Id, b => (AtStart: Touching(bars, b, b.Start), AtEnd: Touching(bars, b, b.End)));
        var chords = new Dictionary<int, List<(RevitSteelBar Web, RevitPoint At)>>();
        var webs = new List<(RevitSteelBar Web, RevitSteelBar Low, RevitSteelBar High)>();
        foreach (var web in bars.Where(b => b.Kind != RevitBarKind.Column && !b.Purlin))
        {
            var (low, high) = web.Start.Z <= web.End.Z ? (web.Start, web.End) : (web.End, web.Start);
            var (under, over) = web.Start.Z <= web.End.Z ? ends[web.Id] : (ends[web.Id].AtEnd, ends[web.Id].AtStart);
            // A alma vai de um banzo ao outro no plano vertical dos dois.
            var pair = under.Where(c => IsChord(c, web)).SelectMany(a => over.Where(b => b.Id != a.Id && IsChord(b, web)).Select(b => (a, b))).FirstOrDefault(p => high.Z - low.Z > Near && Coplanar(p.a, p.b));
            if (pair.a is null)
                continue;
            webs.Add((web, pair.a, pair.b));
            Add(pair.a, low);
            Add(pair.b, high);
            void Add(RevitSteelBar chord, RevitPoint at)
            {
                if (!chords.TryGetValue(chord.Id, out var on))
                    chords[chord.Id] = on = [];
                on.Add((web, at));
            }
        }

        // Banzo recebe alma em mais de um ponto do vão. O X de um painel, só nos cantos, é contraventamento.
        var byId = bars.ToDictionary(b => b.Id);
        bool Real(int id) => chords.TryGetValue(id, out var on) && on.Where(w => w.At.DistanceTo(byId[id].Start) > Near && w.At.DistanceTo(byId[id].End) > Near)
            .Select(w => Math.Round(w.At.DistanceTo(byId[id].Start) / Near)).Distinct().Count() > 1;
        webs.RemoveAll(w => !Real(w.Low.Id) || !Real(w.High.Id));

        var roles = new Dictionary<int, RevitSteelRole>();
        foreach (var chord in webs.SelectMany(w => new[] { w.Low.Id, w.High.Id }).Distinct())
            roles[chord] = webs.Count(w => w.High.Id == chord) > webs.Count(w => w.Low.Id == chord) ? RevitSteelRole.TopChord : RevitSteelRole.BottomChord;
        foreach (var (web, _, _) in webs)
            roles.TryAdd(web.Id, Flat(web) < 0.1 * web.Length ? RevitSteelRole.Vertical : RevitSteelRole.Diagonal);
        foreach (var bar in bars.Where(b => !roles.ContainsKey(b.Id)))
            roles[bar.Id] = RoleOf(bar, ends[bar.Id]);

        var marks = new Dictionary<int, string>();
        foreach (var role in bars.GroupBy(b => roles[b.Id]))
        {
            var (number, last) = (0, (RevitSteelBar?)null);
            foreach (var bar in role.OrderBy(b => b.Section, StringComparer.Ordinal).ThenBy(b => b.Length).ThenBy(b => b.Id))
            {
                if (last is null || last.Section != bar.Section || bar.Length - last.Length > Same)
                    (number, last) = (number + 1, bar);
                marks[bar.Id] = CodeOf(role.Key) + number;
            }
        }

        return new(roles, marks, TrussesOf(bars, webs, roles, marks, ends));
    }

    private static List<RevitSteelTruss> TrussesOf(IReadOnlyList<RevitSteelBar> bars, List<(RevitSteelBar Web, RevitSteelBar Low, RevitSteelBar High)> webs,
        Dictionary<int, RevitSteelRole> roles, Dictionary<int, string> marks, Dictionary<int, (List<RevitSteelBar> AtStart, List<RevitSteelBar> AtEnd)> ends)
    {
        // Banzos ligados pela mesma alma são da mesma treliça.
        var groups = new List<HashSet<int>>();
        foreach (var (web, low, high) in webs)
        {
            var joined = groups.Where(g => g.Contains(low.Id) || g.Contains(high.Id)).ToList();
            groups.RemoveAll(joined.Contains);
            groups.Add([web.Id, low.Id, high.Id, .. joined.SelectMany(g => g)]);
        }

        var byId = bars.ToDictionary(b => b.Id);
        var loaded = bars.Where(b => b.Purlin).SelectMany(b => ends[b.Id].AtStart.Concat(ends[b.Id].AtEnd)).Select(b => b.Id).ToHashSet();
        var trusses = new List<RevitSteelTruss>();
        foreach (var kind in groups.GroupBy(g => g.Any(loaded.Contains)).OrderByDescending(k => k.Key))
        {
            var same = kind.Select(g => g.Order().ToList()).GroupBy(g => ShapeOf(g.ConvertAll(id => byId[id]), marks)).OrderBy(g => g.Min(t => t[0])).ToList();
            for (var i = 0; i < same.Count; i++)
            {
                var equal = same[i].OrderBy(t => t[0]).ToList();
                trusses.Add(new($"{(kind.Key ? "TS" : "VT")}{i + 1}", equal[0], equal));
            }
        }

        return trusses;
    }

    /// <summary>Marcas e lugar das peças na treliça, iguais nas duas em que uma é a outra virada.</summary>
    private static string ShapeOf(List<RevitSteelBar> truss, Dictionary<int, string> marks)
    {
        var longest = truss.MaxBy(b => Flat(b))!;
        var (dx, dy) = ((longest.End.X - longest.Start.X) / Flat(longest), (longest.End.Y - longest.Start.Y) / Flat(longest));
        double On(RevitPoint p) => p.X * dx + p.Y * dy;
        var points = truss.SelectMany(b => new[] { b.Start, b.End }).ToList();
        var (from, to, floor) = (points.Min(On), points.Max(On), points.Min(p => p.Z));
        string Side(Func<RevitPoint, double> at) => string.Join(";", truss.Select(b =>
        {
            var (a, z) = ((At: Step(at(b.Start)), Up: Step(b.Start.Z - floor)), (At: Step(at(b.End)), Up: Step(b.End.Z - floor)));
            return FormattableString.Invariant($"{marks[b.Id]}:{(a.CompareTo(z) <= 0 ? (a, z) : (z, a))}");
        }).Order(StringComparer.Ordinal));
        var (one, other) = (Side(p => On(p) - from), Side(p => to - On(p)));
        return string.CompareOrdinal(one, other) <= 0 ? one : other;

        // Centímetro: o desenho é o mesmo com a diferença de arredondamento dos nós. O décimo de milímetro antes tira o ruído do nó que cai no meio centímetro.
        static double Step(double at) => Math.Round(Math.Round(at, 4), 2);
    }

    private static RevitSteelRole RoleOf(RevitSteelBar bar, (List<RevitSteelBar> AtStart, List<RevitSteelBar> AtEnd) ends)
    {
        if (bar.Kind == RevitBarKind.Column)
            return RevitSteelRole.Column;
        if (bar.Purlin)
            return RevitSteelRole.Purlin;
        var (main, purlin) = (ends.AtStart.Exists(IsMain) && ends.AtEnd.Exists(IsMain), ends.AtStart.Concat(ends.AtEnd).Any(b => b.Purlin));
        return !main && purlin ? bar.Rod ? RevitSteelRole.SagRod : RevitSteelRole.FlyBrace
            : bar.Kind == RevitBarKind.Beam ? RevitSteelRole.Beam
            : RevitSteelRole.Bracing;

        static bool IsMain(RevitSteelBar b) => !b.Purlin && b.Kind != RevitBarKind.Brace;
    }

    private static List<RevitSteelBar> Touching(IReadOnlyList<RevitSteelBar> bars, RevitSteelBar own, RevitPoint point) => bars.Where(b => b.Id != own.Id && Distance(b, point) < Near).ToList();

    private static bool IsChord(RevitSteelBar bar, RevitSteelBar web) => bar is { Kind: RevitBarKind.Beam, Purlin: false } && bar.Length > web.Length && Coplanar(bar, web);

    private static double Flat(RevitSteelBar bar) => Math.Sqrt(Math.Pow(bar.End.X - bar.Start.X, 2) + Math.Pow(bar.End.Y - bar.Start.Y, 2));

    /// <summary>Se as duas estão no mesmo plano vertical, o da primeira.</summary>
    private static bool Coplanar(RevitSteelBar chord, RevitSteelBar other)
    {
        var flat = Flat(chord);
        if (flat < Near)
            return false;
        var (nx, ny) = (-(chord.End.Y - chord.Start.Y) / flat, (chord.End.X - chord.Start.X) / flat);
        return new[] { other.Start, other.End }.All(p => Math.Abs((p.X - chord.Start.X) * nx + (p.Y - chord.Start.Y) * ny) < Near);
    }

    private static double Distance(RevitSteelBar bar, RevitPoint p)
    {
        var (dx, dy, dz) = (bar.End.X - bar.Start.X, bar.End.Y - bar.Start.Y, bar.End.Z - bar.Start.Z);
        var length = dx * dx + dy * dy + dz * dz;
        var t = length > 0 ? Math.Clamp(((p.X - bar.Start.X) * dx + (p.Y - bar.Start.Y) * dy + (p.Z - bar.Start.Z) * dz) / length, 0, 1) : 0;
        return p.DistanceTo(new(bar.Start.X + t * dx, bar.Start.Y + t * dy, bar.Start.Z + t * dz));
    }
}
