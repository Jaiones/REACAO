using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>Desenho das diagonais em cada face da torre treliçada.</summary>
public enum TowerBracing
{
    /// <summary>
    /// Duas diagonais por painel, cruzadas e ligadas no cruzamento (X): cada diagonal vai em dois trechos contínuos no nó do
    /// meio e rotulados nos cantos, para o nó do cruzamento ter rigidez fora da face.
    /// </summary>
    X,

    /// <summary>Uma diagonal por painel, alternando o sentido de um painel para o outro (zigue-zague).</summary>
    Single,

    /// <summary>
    /// Duas diagonais por painel, das pontas da horizontal de baixo até o meio da de cima (V invertido, ou K na face).
    /// </summary>
    K,
}

public static partial class GeneratorEdits
{
    /// <summary>
    /// Linhas de uma torre treliçada de seção poligonal regular (3 lados = triangular, 4 = quadrada), com o eixo vertical
    /// passando por <paramref name="baseCenter"/>: largura da face <paramref name="baseWidth"/> na base e
    /// <paramref name="topWidth"/> no topo (iguais = torre reta; menor no topo = afunilada, com a largura variando
    /// linearmente), altura <paramref name="height"/> em <paramref name="panels"/> painéis iguais. As montantes são
    /// pilares; as horizontais (vigas) fecham cada nível acima da base; as diagonais seguem <paramref name="bracing"/>.
    /// Na torre quadrada as faces ficam perpendiculares a X e a Y. Medidas em m.
    /// </summary>
    public static IReadOnlyList<TrussLine> TowerLines(Vec3 baseCenter, int sides, double baseWidth, double topWidth, double height,
        int panels, TowerBracing bracing)
    {
        if (sides is < 3 or > 12)
            throw new ArgumentException("A torre precisa de 3 a 12 lados (3 = triangular, 4 = quadrada).");
        if (!double.IsFinite(height) || height <= DrawEdits.MergeTolerance)
            throw new ArgumentException("A altura da torre precisa ser um número positivo.");
        if (panels < 1)
            throw new ArgumentException("A torre precisa de pelo menos 1 painel.");
        if (!double.IsFinite(baseWidth) || !double.IsFinite(topWidth) || baseWidth <= DrawEdits.MergeTolerance || topWidth <= DrawEdits.MergeTolerance)
            throw new ArgumentException("As larguras da face na base e no topo precisam ser positivas.");

        // Vértice j do nível k: raio do círculo que passa pelos cantos = largura da face / (2·sen(π/n)); o primeiro canto
        // a π/n deixa uma face perpendicular a X (na quadrada, todas as faces nos eixos).
        Vec3 Corner(int k, int j)
        {
            var width = baseWidth + (topWidth - baseWidth) * k / panels;
            var radius = width / (2 * Math.Sin(Math.PI / sides));
            var angle = Math.PI / sides + 2 * Math.PI * j / sides;
            return baseCenter + new Vec3(radius * Math.Cos(angle), radius * Math.Sin(angle), height * k / panels);
        }

        var lines = new List<TrussLine>();
        void Add(Vec3 a, Vec3 b, MemberRole role) => lines.Add(new TrussLine(a, b, role));
        for (var k = 0; k < panels; k++)
        {
            for (var j = 0; j < sides; j++)
            {
                var next = (j + 1) % sides;
                Vec3 a = Corner(k, j), b = Corner(k, next), c = Corner(k + 1, next), e = Corner(k + 1, j);
                Add(a, e, MemberRole.Column);
                var mid = (e + c) * 0.5;
                if (bracing == TowerBracing.K)
                {
                    // a horizontal de cima vai em dois trechos, para o nó do meio receber as diagonais
                    Add(e, mid, MemberRole.Beam);
                    Add(mid, c, MemberRole.Beam);
                }
                else
                {
                    Add(e, c, MemberRole.Beam);
                }

                switch (bracing)
                {
                    case TowerBracing.X:
                        // Os trechos saem dos cantos e chegam ao cruzamento (Tower rotula a ponta do canto).
                        var x = DrawEdits.Crossing(a, c, b, e) ?? (a + c) * 0.5;
                        Add(a, x, MemberRole.Brace);
                        Add(c, x, MemberRole.Brace);
                        Add(b, x, MemberRole.Brace);
                        Add(e, x, MemberRole.Brace);
                        break;
                    case TowerBracing.Single:
                        if (k % 2 == 0)
                            Add(a, c, MemberRole.Brace);
                        else
                            Add(b, e, MemberRole.Brace);
                        break;
                    default:
                        Add(a, mid, MemberRole.Brace);
                        Add(b, mid, MemberRole.Brace);
                        break;
                }
            }
        }

        return lines;
    }

    /// <summary>
    /// Torre treliçada: barras de <see cref="TowerLines"/>. Montantes e horizontais de pórtico, diagonais rotuladas
    /// (treliça; no X, trechos de pórtico rotulados no canto e contínuos no cruzamento), cada grupo com a sua seção; os pés das montantes recebem <paramref name="support"/>. As horizontais de
    /// pórtico seguram o giro da montante em torno do próprio eixo (com tudo rotulado, a montante de pé rotulado gira solta)
    /// e, no K, o nó do meio da horizontal, que só tem barras no plano da face, para fora dela.
    /// </summary>
    public static EditCommand Tower(Vec3 baseCenter, int sides, double baseWidth, double topWidth, double height, int panels,
        TowerBracing bracing, Section leg, Section brace, Section horizontal, Material material, SupportType support = SupportType.Pinned)
    {
        var lines = TowerLines(baseCenter, sides, baseWidth, topWidth, height, panels, bracing);
        return new EditCommand("edit.generateTower", d =>
        {
            var crossed = bracing == TowerBracing.X;
            foreach (var l in lines)
            {
                var id = d.NextMemberId;
                d = DrawEdits.AddMember(l.Start, l.End, l.Role switch
                {
                    MemberRole.Column => leg,
                    MemberRole.Beam => horizontal,
                    _ => brace,
                }, material, l.Role == MemberRole.Brace && !crossed ? MemberKind.Truss : MemberKind.Frame, l.Role).Apply(d);
                // Torre quadrada: abas da montante paralelas às faces, com o vértice para fora. No eixo padrão a montante
                // afunilada sai a 45° das faces e nenhuma chapa de nó encosta nela.
                if (sides == 4 && l.Role == MemberRole.Column && d.Members.TryGetValue(id, out var post))
                {
                    var axes = post.LocalAxes();
                    var (ix, iy) = (baseCenter.X - l.Start.X, baseCenter.Y - l.Start.Y);
                    var inward = Math.Atan2(ix * axes[2, 0] + iy * axes[2, 1], ix * axes[1, 0] + iy * axes[1, 1]);
                    d = d with { Members = d.Members.SetItem(id, post.With(rollAngle: inward - Math.PI / 4)) };
                }

                if (crossed && l.Role == MemberRole.Brace && d.Members.TryGetValue(id, out var half))
                    d = d with { Members = d.Members.SetItem(id, half.WithConnections(EndConnection.Pinned, half.ConnectionAtEnd)) };
            }
            var feet = lines.Where(l => l.Role == MemberRole.Column && Math.Abs(l.Start.Z - baseCenter.Z) < DrawEdits.MergeTolerance)
                .Select(l => DrawEdits.NodeAt(d, l.Start)!.Id).ToList();
            return support == SupportType.None ? d : DrawEdits.SetSupports(feet, support).Apply(d);
        }, lines.Count);
    }
}
