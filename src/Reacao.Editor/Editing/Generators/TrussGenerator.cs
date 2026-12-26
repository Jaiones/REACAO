using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>Desenho das diagonais da treliça plana.</summary>
public enum TrussPattern
{
    /// <summary>Montantes em todos os nós; diagonais descendo para o meio do vão (tracionadas sob carga de gravidade).</summary>
    Pratt,

    /// <summary>Montantes em todos os nós; diagonais subindo para o meio do vão (comprimidas sob carga de gravidade).</summary>
    Howe,

    /// <summary>
    /// Diagonais alternadas, sem montantes no meio: cada painel é meio módulo, com a base nos nós pares e o topo nos ímpares.
    /// </summary>
    Warren,
}

public static partial class GeneratorEdits
{
    /// <summary>Uma barra da treliça: pontas e função (banzo como viga, diagonal e montante como diagonal).</summary>
    public readonly record struct TrussLine(Vec3 Start, Vec3 End, MemberRole Role);

    /// <summary>
    /// Linhas de uma treliça plana (roteiro 5.2c) no plano vertical que passa pela origem, ao longo de X (ou de Y): vão
    /// <paramref name="span"/> em <paramref name="panels"/> painéis iguais (número par), banzo inferior reto e superior
    /// com altura <paramref name="endHeight"/> nos apoios e <paramref name="midHeight"/> no meio. Alturas iguais dão
    /// banzos paralelos; a do meio maior dá o banzo curvo (parábola), ou em duas águas retas com <paramref name="straightTop"/>;
    /// a dos apoios nula dá a treliça triangular, em duas águas retas. Medidas em m.
    /// </summary>
    public static IReadOnlyList<TrussLine> TrussLines(Vec3 origin, TrussPattern pattern, double span, int panels, double endHeight,
        double midHeight, bool alongY = false, bool straightTop = false)
    {
        if (!double.IsFinite(span) || span <= DrawEdits.MergeTolerance)
            throw new ArgumentException("O vão da treliça precisa ser um número positivo.");
        if (panels < 2 || panels % 2 != 0)
            throw new ArgumentException("A treliça precisa de um número par de painéis, pelo menos 2.");
        if (!double.IsFinite(endHeight) || !double.IsFinite(midHeight) || endHeight < 0 || midHeight <= DrawEdits.MergeTolerance)
            throw new ArgumentException("A altura no meio precisa ser positiva, e a dos apoios, positiva ou nula.");

        var n = panels;
        Vec3 At(double x, double z) => alongY ? origin + new Vec3(0, x, z) : origin + new Vec3(x, 0, z);
        Vec3 Bottom(int i) => At(span * i / n, 0);
        // shortcut: banzo curvo em parábola pelos três pontos (apoios e meio); arco de círculo se algum projeto pedir.
        Vec3 Top(int i)
        {
            var t = (double)i / n;
            // Triangular (apoio nulo): duas águas retas; a parábola seria o funicular das cargas nos nós e zeraria as diagonais.
            if (endHeight <= DrawEdits.MergeTolerance || straightTop)
                return At(span * t, endHeight + (midHeight - endHeight) * (1 - Math.Abs(2 * t - 1)));
            return At(span * t, endHeight + (midHeight - endHeight) * 4 * t * (1 - t));
        }

        var lines = new List<TrussLine>();
        void Add(Vec3 a, Vec3 b, MemberRole role)
        {
            if ((a - b).Length > DrawEdits.MergeTolerance && !lines.Any(l => (l.Start == a && l.End == b) || (l.Start == b && l.End == a)))
                lines.Add(new(a, b, role));
        }

        // Na Warren as diagonais alternam: a base só tem os nós pares e o topo, os ímpares (mais as pontas).
        var warren = pattern == TrussPattern.Warren;
        var bottom = Enumerable.Range(0, n + 1).Where(i => !warren || i % 2 == 0).ToList();
        var top = Enumerable.Range(0, n + 1).Where(i => !warren || i % 2 == 1 || i == 0 || i == n).ToList();
        for (var k = 0; k + 1 < bottom.Count; k++)
            Add(Bottom(bottom[k]), Bottom(bottom[k + 1]), MemberRole.Beam);
        for (var k = 0; k + 1 < top.Count; k++)
            Add(Top(top[k]), Top(top[k + 1]), MemberRole.Beam);

        foreach (var i in warren ? [0, n] : Enumerable.Range(0, n + 1))
            Add(Bottom(i), Top(i), MemberRole.Brace);

        for (var i = 0; i < n; i++)
        {
            var leftHalf = i < n / 2;
            var descending = pattern switch
            {
                TrussPattern.Pratt => leftHalf,
                TrussPattern.Howe => !leftHalf,
                _ => i % 2 == 1,
            };
            // Descendo da esquerda para a direita: do topo em i à base em i + 1.
            if (descending)
                Add(Top(i), Bottom(i + 1), MemberRole.Brace);
            else
                Add(Bottom(i), Top(i + 1), MemberRole.Brace);
        }

        return lines;
    }

    /// <summary>
    /// Treliça plana: barras de <see cref="TrussLines"/>, todas rotuladas (treliça), com a seção de banzo e a de diagonal e
    /// montante. Apoio fixo (rótula) no primeiro nó da base e rótula móvel ao longo do vão no último: a treliça biapoiada.
    /// Sem <paramref name="supports"/> a treliça não ganha apoio e se liga às barras de pórtico em que se apoia (pilares
    /// que passam pelos nós dela se dividem ali); os banzos ficam contínuos (pórtico), para segurar o giro das terças e
    /// das barras que chegam neles, e só as diagonais e montantes ficam rotulados. Com <paramref name="rigid"/> todas as
    /// barras ficam de pórtico (nós soldados, como modelam muitos projetos de treliça de perfil formado a frio). O banzo inferior vira um grupo de flecha com L/250, para a flecha da
    /// treliça inteira. Com apoios, no modelo espacial, os demais nós ficam travados fora do plano da treliça.
    /// </summary>
    public static EditCommand Truss(Vec3 origin, TrussPattern pattern, double span, int panels, double endHeight, double midHeight,
        bool alongY, Section chord, Section web, Material material, bool straightTop = false, bool supports = true, bool rigid = false)
    {
        var lines = TrussLines(origin, pattern, span, panels, endHeight, midHeight, alongY, straightTop);
        return new EditCommand("edit.generateTruss", d =>
        {
            var before = d.Members.Keys.ToHashSet();
            if (!supports)
            {
                // Sobre pilares: os nós da treliça dividem antes as barras de pórtico em que caem, e o trecho do pilar
                // entre dois nós dela faz o papel do montante (a barra repetida não entra).
                foreach (var p in lines.SelectMany(l => new[] { l.Start, l.End }))
                    d = DrawEdits.EnsureNode(d, p).Doc;
                d = DrawEdits.SplitAtNodes(d, DrawEdits.MergeTolerance).Doc;
            }

            foreach (var l in lines)
                foreach (var (a, b) in supports ? [(l.Start, l.End)] : Pieces(d, l.Start, l.End))
                    d = DrawEdits.AddMember(a, b, l.Role == MemberRole.Beam ? chord : web, material,
                        rigid || (!supports && l.Role == MemberRole.Beam) ? MemberKind.Frame : MemberKind.Truss, l.Role).Apply(d);
            var (first, last) = TrussSupports(origin, span, alongY);
            // Flecha da treliça inteira: grupo de flecha no banzo inferior, de apoio a apoio, com L/250 (ABNT NBR 8800:2024,
            // Tabela B.1, vigas de cobertura); sem ele cada barra mede a flecha só entre os próprios nós.
            var bottom = d.Members.Values.Where(m => !before.Contains(m.Id) && m.Design?.Role == MemberRole.Beam && Math.Abs(m.Start.Z - origin.Z) < DrawEdits.MergeTolerance
                    && Math.Abs(m.End.Z - origin.Z) < DrawEdits.MergeTolerance)
                .OrderBy(m => alongY ? Math.Min(m.Start.Y, m.End.Y) : Math.Min(m.Start.X, m.End.X)).Select(m => m.Id).ToList();
            if (bottom.Count > 1 && d.DeflectionGroups.All(g => !g.Members.Intersect(bottom).Any()))
                d = d with
                {
                    DeflectionGroups = d.DeflectionGroups.Add(new DeflectionGroup($"Treliça {d.DeflectionGroups.Count + 1}", bottom,
                        new DeflectionLimits { Total = new DeflectionLimit(250) })),
                };
            if (!supports)
                return d;
            d = DrawEdits.SetSupports([DrawEdits.NodeAt(d, first)!.Id], SupportType.Pinned).Apply(d);
            d = DrawEdits.SetSupports([DrawEdits.NodeAt(d, last)!.Id], alongY ? SupportType.RollerY : SupportType.RollerX).Apply(d);
            if (d.Space != ModelSpace.Space)
                return d;
            // No modelo espacial, a treliça de barras rotuladas não tem rigidez nenhuma fora do próprio plano (mecanismo em cada
            // nó): os nós ficam travados fora do plano, como pelas terças e pelo contraventamento que a seguram na obra. O modelo
            // continua espacial: passar a plano XZ travava o cálculo quando a treliça era copiada ou girada para fora do plano, e
            // as cópias levam os apoios.
            var outOfPlane = lines.SelectMany(l => new[] { l.Start, l.End }).Select(p => DrawEdits.NodeAt(d, p)!.Id).Distinct()
                .Where(id => !d.Supports.ContainsKey(id)).ToList();
            bool[] fixes = [alongY, !alongY, false, false, false, false];
            return DrawEdits.SetSupportsCustom(outOfPlane, fixes, new double[6]).Apply(d);
        }, lines.Count);
    }

    // Trechos da linha entre os nós que já existem sobre ela (o nó de um pilar ou de outra treliça no meio de um banzo).
    private static IEnumerable<(Vec3, Vec3)> Pieces(ModelDocument d, Vec3 a, Vec3 b)
    {
        var ab = b - a;
        var length = ab.Length;
        var cuts = d.Nodes.Values.Select(n => new Vec3(n.X, n.Y, n.Z))
            .Select(p => (P: p, T: Vec3.Dot(p - a, ab) / (length * length)))
            .Where(x => x.T * length > DrawEdits.MergeTolerance && (1 - x.T) * length > DrawEdits.MergeTolerance
                && (a + ab * x.T - x.P).Length < DrawEdits.MergeTolerance)
            .OrderBy(x => x.T).Select(x => x.P).ToList();
        var points = cuts.Prepend(a).Append(b).ToList();
        return points.Zip(points.Skip(1));
    }

    /// <summary>Pontos dos dois apoios da treliça: as pontas do banzo inferior.</summary>
    public static (Vec3 First, Vec3 Last) TrussSupports(Vec3 origin, double span, bool alongY) =>
        (origin, origin + (alongY ? new Vec3(0, span, 0) : new Vec3(span, 0, 0)));
}
