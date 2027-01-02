using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class GeneratorEdits
{
    /// <summary>
    /// Treliça espacial de duas camadas (quadrado sobre quadrado defasado): malha de cima com <paramref name="nx"/> ×
    /// <paramref name="ny"/> módulos de <paramref name="module"/> m na cota <paramref name="depth"/> acima de
    /// <paramref name="origin"/>, malha de baixo deslocada meio módulo nas duas direções (um nó no centro de cada módulo de
    /// cima) e quatro diagonais de cada nó de baixo aos cantos do módulo. Todas as barras rotuladas (só esforço normal); banzos
    /// de cima e de baixo em <paramref name="chord"/> (papel viga, para o nó de tubo achar o banzo contínuo) e diagonais em
    /// <paramref name="web"/>. Apoios nos nós de cima do contorno (ou só nos quatro cantos, com <paramref name="corners"/>):
    /// fixo num canto, rótula móvel em X no canto seguinte ao longo de X e apoio só vertical nos demais. Cria o caso permanente
    /// (peso próprio e telhado de <paramref name="roof"/> kN/m²) e o de sobrecarga de cobertura (<paramref name="live"/>
    /// kN/m²), nos nós de cima pela área de cada um, e a flecha L/250 pelas linhas do meio do banzo de baixo
    /// (ABNT NBR 8800:2024, Tabela B.1, treliças de cobertura).
    /// </summary>
    public static EditCommand SpaceTruss(Vec3 origin, int nx, int ny, double module, double depth, Section chord, Section web, Material material,
        double roof, double live, bool corners = false)
    {
        if (nx < 1 || ny < 1)
            throw new ArgumentException("A treliça espacial precisa de pelo menos um módulo em cada direção.");
        if (!double.IsFinite(module) || module <= DrawEdits.MergeTolerance || !double.IsFinite(depth) || depth <= DrawEdits.MergeTolerance)
            throw new ArgumentException("O módulo e a altura da treliça espacial precisam ser positivos.");
        Vec3 Top(int i, int j) => origin + new Vec3(i * module, j * module, depth);
        Vec3 Bottom(int i, int j) => origin + new Vec3((i + 0.5) * module, (j + 0.5) * module, 0);
        var lines = new List<TrussLine>();
        for (var j = 0; j <= ny; j++)
            for (var i = 0; i < nx; i++)
                lines.Add(new(Top(i, j), Top(i + 1, j), MemberRole.Beam));
        for (var i = 0; i <= nx; i++)
            for (var j = 0; j < ny; j++)
                lines.Add(new(Top(i, j), Top(i, j + 1), MemberRole.Beam));
        for (var j = 0; j < ny; j++)
            for (var i = 0; i + 1 < nx; i++)
                lines.Add(new(Bottom(i, j), Bottom(i + 1, j), MemberRole.Beam));
        for (var i = 0; i < nx; i++)
            for (var j = 0; j + 1 < ny; j++)
                lines.Add(new(Bottom(i, j), Bottom(i, j + 1), MemberRole.Beam));
        for (var i = 0; i < nx; i++)
            for (var j = 0; j < ny; j++)
                foreach (var (a, b) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) })
                    lines.Add(new(Bottom(i, j), Top(i + a, j + b), MemberRole.Brace));

        return new EditCommand("edit.generateSpaceTruss", d =>
        {
            var before = d.Members.Keys.ToHashSet();
            foreach (var l in lines)
                d = DrawEdits.AddMember(l.Start, l.End, l.Role == MemberRole.Beam ? chord : web, material, MemberKind.Truss, l.Role).Apply(d);

            int Node(Vec3 p) => DrawEdits.NodeAt(d, p)!.Id;
            var edge = new List<(int I, int J)>();
            for (var i = 0; i <= nx; i++)
                for (var j = 0; j <= ny; j++)
                    if ((i == 0 || i == nx || j == 0 || j == ny) && (!corners || (i == 0 || i == nx) && (j == 0 || j == ny)))
                        edge.Add((i, j));
            d = DrawEdits.SetSupports([Node(Top(0, 0))], SupportType.Pinned).Apply(d);
            d = DrawEdits.SetSupports([Node(Top(nx, 0))], SupportType.RollerX).Apply(d);
            d = DrawEdits.SetSupports([.. edge.Where(e => e != (0, 0) && e != (nx, 0)).Select(e => Node(Top(e.I, e.J)))], SupportType.RollerZ).Apply(d);

            // Flecha pelas linhas do meio do banzo de baixo, nas duas direções.
            foreach (var alongX in new[] { true, false })
            {
                var mid = (alongX ? ny : nx) / 2;
                var row = d.Members.Values.Where(m => !before.Contains(m.Id) && m.Design?.Role == MemberRole.Beam
                        && Math.Abs(m.Start.Z - origin.Z) < DrawEdits.MergeTolerance && Math.Abs(m.End.Z - origin.Z) < DrawEdits.MergeTolerance
                        && (alongX
                            ? Math.Abs(m.Start.Y - Bottom(0, mid).Y) < DrawEdits.MergeTolerance && Math.Abs(m.End.Y - Bottom(0, mid).Y) < DrawEdits.MergeTolerance
                            : Math.Abs(m.Start.X - Bottom(mid, 0).X) < DrawEdits.MergeTolerance && Math.Abs(m.End.X - Bottom(mid, 0).X) < DrawEdits.MergeTolerance))
                    .OrderBy(m => alongX ? Math.Min(m.Start.X, m.End.X) : Math.Min(m.Start.Y, m.End.Y)).Select(m => m.Id).ToList();
                if (row.Count > 1)
                    d = d with
                    {
                        DeflectionGroups = d.DeflectionGroups.Add(new DeflectionGroup($"Treliça espacial {d.DeflectionGroups.Count + 1}", row,
                            new DeflectionLimits { Total = new DeflectionLimit(250) })),
                    };
            }

            // Telhado e sobrecarga nos nós de cima, pela área de influência de cada um (meio módulo para cada lado).
            ImmutableList<object> Roof(double q)
            {
                var loads = ImmutableList.CreateBuilder<object>();
                if (q <= 0)
                    return loads.ToImmutable();
                for (var i = 0; i <= nx; i++)
                    for (var j = 0; j <= ny; j++)
                    {
                        var area = module * module * (i == 0 || i == nx ? 0.5 : 1) * (j == 0 || j == ny ? 0.5 : 1);
                        loads.Add(new NodalLoad(d.Nodes[Node(Top(i, j))], Fz: -q * area));
                    }
                return loads.ToImmutable();
            }

            var (g, qk) = (d.NextLoadCaseKey, d.NextLoadCaseKey + 1);
            // Com um caso de peso próprio já no projeto, o G fica só com o telhado (o peso das barras contava duas vezes).
            var own = d.LoadCases.FirstOrDefault(c => c.IncludeSelfWeight);
            d = d with
            {
                LoadCases = d.LoadCases
                    .Add(new LoadCaseEntry(g, "G treliça espacial", own is null, 1.0, Roof(roof))
                    {
                        Nature = LoadNature.Permanent,
                        Description = own is null ? $"Peso próprio e telhado de {roof:0.##} kN/m² nos nós de cima."
                            : $"Telhado de {roof:0.##} kN/m² nos nós de cima (o peso próprio está em \"{own.Name}\").",
                    })
                    .Add(new LoadCaseEntry(qk, "Q cobertura", false, 1.0, Roof(live))
                    {
                        Nature = LoadNature.Variable,
                        Description = $"Sobrecarga de cobertura de {live:0.##} kN/m² nos nós de cima (ABNT NBR 8800:2024, B.5.1).",
                    }),
                NextLoadCaseKey = qk + 1,
            };
            return d;
        }, lines.Count);
    }
}
