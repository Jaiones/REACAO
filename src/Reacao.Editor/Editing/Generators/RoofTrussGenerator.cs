using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

public static partial class GeneratorEdits
{
    /// <summary>
    /// Galpão de duas águas com tesouras treliçadas no lugar das vigas de alma cheia: aplica <paramref name="shed"/> (o
    /// <see cref="Shed"/> de uma nave, sem pilaretes de oitão) e, em cada pórtico, troca as vigas pelo banzo superior
    /// (seção <paramref name="chord"/>, de pórtico, já dividido nas terças), põe o banzo inferior reto a
    /// <paramref name="depth"/> abaixo do beiral (os pilares se dividem nele: com os dois nós no pilar, a tesoura e os
    /// pilares fazem o pórtico) e montantes e diagonais rotulados (<paramref name="web"/>) em cada terça, no desenho
    /// <paramref name="pattern"/>. O banzo inferior, que comprime na sucção do vento, fica travado fora do plano por escoras
    /// ao longo de Y em nós alternados, presas nos módulos das pontas por diagonais verticais entre as tesouras (do nó de
    /// baixo de uma ao de cima da vizinha), na seção do banzo: com o módulo inteiro de comprimento, a do montante passa da
    /// esbeltez 200. Medidas em m.
    /// </summary>
    public static EditCommand TrussRafters(EditCommand shed, Vec3 origin, double span, IReadOnlyList<double> bays, double eave, double depth,
        TrussPattern pattern, Section chord, Section web, Material material)
    {
        if (!double.IsFinite(depth) || depth <= DrawEdits.MergeTolerance || depth >= eave - origin.Z)
            throw new ArgumentException("A altura da tesoura no apoio precisa ser positiva e menor que o pé-direito.");
        const double tol = DrawEdits.MergeTolerance;
        var frames = new List<double> { origin.Y };
        foreach (var b in bays)
            frames.Add(frames[^1] + b);
        var zb = eave - depth;
        return shed with
        {
            NameKey = "edit.generateRoofTruss",
            Apply = d =>
            {
                d = shed.Apply(d);
                var bottomStations = new List<double>();
                foreach (var y in frames)
                {
                    bool InFrame(Member m) => Math.Abs(m.Start.Y - y) < tol && Math.Abs(m.End.Y - y) < tol;
                    var rafters = d.Members.Values.Where(m => InFrame(m) && m.Design?.Role == MemberRole.Beam
                        && m.Start.Z >= eave - tol && m.End.Z >= eave - tol).ToList();
                    if (rafters.Count == 0)
                        throw new ArgumentException("Pórtico sem vigas para virar tesoura.");
                    foreach (var r in rafters)
                        d = d with { Members = d.Members.SetItem(r.Id, r.With(section: chord, material: material)) };
                    var top = rafters.SelectMany(m => new[] { m.Start, m.End }).DistinctBy(n => n.Id).OrderBy(n => n.X).ToList();
                    if (top.Count < 3 || Math.Abs(top[0].X - origin.X) > tol || Math.Abs(top[^1].X - origin.X - span) > tol)
                        throw new ArgumentException("A tesoura treliçada vale para o galpão de uma nave, sem pilaretes de oitão.");
                    Vec3 Top(int i) => new(top[i].X, y, top[i].Z);
                    Vec3 Bottom(int i) => new(top[i].X, y, zb);
                    for (var i = 0; i + 1 < top.Count; i++)
                        d = DrawEdits.AddMember(Bottom(i), Bottom(i + 1), chord, material, MemberKind.Frame, MemberRole.Beam).Apply(d);
                    // Nas pontas o pilar faz o montante (ele passa pelos dois nós); no meio, um montante em cada terça.
                    for (var i = 1; i + 1 < top.Count; i++)
                        d = DrawEdits.AddMember(Bottom(i), Top(i), web, material, MemberKind.Truss, MemberRole.Brace).Apply(d);
                    var n = top.Count - 1;
                    for (var i = 0; i < n; i++)
                    {
                        var leftHalf = i < n / 2;
                        var descending = pattern switch
                        {
                            TrussPattern.Pratt => leftHalf,
                            TrussPattern.Howe => !leftHalf,
                            _ => i % 2 == 1,
                        };
                        d = descending
                            ? DrawEdits.AddMember(Top(i), Bottom(i + 1), web, material, MemberKind.Truss, MemberRole.Brace).Apply(d)
                            : DrawEdits.AddMember(Bottom(i), Top(i + 1), web, material, MemberKind.Truss, MemberRole.Brace).Apply(d);
                    }
                    if (bottomStations.Count == 0)
                        bottomStations = [.. Enumerable.Range(1, n - 1).Where(i => i % 2 == 0).Select(i => top[i].X)];
                }

                // Pilares divididos no banzo inferior.
                foreach (var y in frames)
                    foreach (var x in new[] { origin.X, origin.X + span })
                        d = DrawEdits.EnsureNode(d, new Vec3(x, y, zb)).Doc;
                d = DrawEdits.SplitAtNodes(d, tol).Doc;

                // Banzos rotulados no pilar: a tesoura se liga ao pilar pelos dois nós (o pórtico vem do pilar contínuo entre eles),
                // e a ligação de cada banzo no pilar leva só esforço normal e cortante, como a cartela supõe.
                foreach (var m in d.Members.Values.Where(m => m.Section == chord && frames.Any(y => Math.Abs(m.Start.Y - y) < tol && Math.Abs(m.End.Y - y) < tol)).ToList())
                {
                    bool AtColumn(Node p) => Math.Abs(p.X - origin.X) < tol || Math.Abs(p.X - origin.X - span) < tol;
                    if (AtColumn(m.Start) || AtColumn(m.End))
                        d = d with { Members = d.Members.SetItem(m.Id, m.WithConnections(AtColumn(m.Start) ? EndConnection.Pinned : m.ConnectionAtStart,
                            AtColumn(m.End) ? EndConnection.Pinned : m.ConnectionAtEnd)) };
                }

                // Escoras do banzo inferior ao longo de Y e diagonais verticais nos módulos das pontas.
                foreach (var x in bottomStations)
                {
                    for (var k = 0; k + 1 < frames.Count; k++)
                        d = DrawEdits.AddMember(new Vec3(x, frames[k], zb), new Vec3(x, frames[k + 1], zb), chord, material, MemberKind.Truss, MemberRole.Brace).Apply(d);
                    foreach (var (from, to) in new[] { (0, 1), (frames.Count - 1, frames.Count - 2) }.Distinct())
                    {
                        var topNode = d.Nodes.Values.FirstOrDefault(p => Math.Abs(p.X - x) < tol && Math.Abs(p.Y - frames[to]) < tol && p.Z > zb + tol
                            && d.Members.Values.Any(m => m.Design?.Role == MemberRole.Beam && (m.Start.Id == p.Id || m.End.Id == p.Id) && m.Start.Z >= eave - tol && m.End.Z >= eave - tol));
                        if (topNode is not null)
                            d = DrawEdits.AddMember(new Vec3(x, frames[from], zb), new Vec3(topNode.X, topNode.Y, topNode.Z), chord, material, MemberKind.Truss, MemberRole.Brace).Apply(d);
                    }
                }
                return d;
            },
        };
    }
}
