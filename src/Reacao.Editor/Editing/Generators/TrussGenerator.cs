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
    /// banzos paralelos; a do meio maior dá o banzo curvo (parábola); a dos apoios nula dá a treliça triangular, em duas águas retas. Medidas em m.
    /// </summary>
    public static IReadOnlyList<TrussLine> TrussLines(Vec3 origin, TrussPattern pattern, double span, int panels, double endHeight,
        double midHeight, bool alongY = false)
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
            if (endHeight <= DrawEdits.MergeTolerance)
                return At(span * t, midHeight * (1 - Math.Abs(2 * t - 1)));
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
    /// O banzo inferior vira um grupo de flecha com L/250, para a flecha da treliça inteira.
    /// </summary>
    public static EditCommand Truss(Vec3 origin, TrussPattern pattern, double span, int panels, double endHeight, double midHeight,
        bool alongY, Section chord, Section web, Material material)
    {
        var lines = TrussLines(origin, pattern, span, panels, endHeight, midHeight, alongY);
        return new EditCommand("edit.generateTruss", d =>
        {
            var before = d.Members.Keys.ToHashSet();
            foreach (var l in lines)
                d = DrawEdits.AddMember(l.Start, l.End, l.Role == MemberRole.Beam ? chord : web, material, MemberKind.Truss, l.Role).Apply(d);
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
            d = DrawEdits.SetSupports([DrawEdits.NodeAt(d, first)!.Id], SupportType.Pinned).Apply(d);
            return DrawEdits.SetSupports([DrawEdits.NodeAt(d, last)!.Id], alongY ? SupportType.RollerY : SupportType.RollerX).Apply(d);
        }, lines.Count);
    }

    /// <summary>Pontos dos dois apoios da treliça: as pontas do banzo inferior.</summary>
    public static (Vec3 First, Vec3 Last) TrussSupports(Vec3 origin, double span, bool alongY) =>
        (origin, origin + (alongY ? new Vec3(0, span, 0) : new Vec3(span, 0, 0)));
}
