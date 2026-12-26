using System.Collections.Immutable;
using System.Globalization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>
/// Laje mista de steel deck do prédio: altura da fôrma, espessura do concreto acima dela (m) e f_ck (MPa). Os conectores
/// são pinos com cabeça de <see cref="StudDiameter"/> (m) e f_u <see cref="StudFu"/> (MPa) a cada <see cref="StudSpacing"/> (m),
/// em pares nas vigas principais (nervuras paralelas à viga, onde cabe a fileira dupla e o grau de interação pede mais).
/// </summary>
public sealed record DeckSlab(double FormHeight, double TopThickness, double Fck, double StudDiameter = 0.019, double StudFu = 415, double StudSpacing = 0.3);

public static partial class GeneratorEdits
{
    /// <summary>
    /// Prédio de aço de andares (roteiro 5.2d): pórtico espacial contraventado com vigas rotuladas. Pilares contínuos em
    /// cada cruzamento de eixos (uma barra por pavimento); em cada piso, vigas principais ao longo de X divididas nas
    /// <paramref name="secondaries"/> secundárias por vão (ao longo de Y, rotuladas) e vigas ao longo de Y nos eixos. X de
    /// contraventamento em todos os pavimentos nos vãos <paramref name="bracedX"/> das fachadas y = 0 e y = fim e nos vãos
    /// <paramref name="bracedY"/> das fachadas x = 0 e x = fim (padrão: o vão do meio). Cada piso é um diafragma rígido (a
    /// laje) e tem um pano de carga por vão, numa direção ao longo de X (a fôrma apoia nas secundárias). Com
    /// <paramref name="deck"/>, as vigas recebem o critério de viga mista (ABNT NBR 8800:2024, Anexo L). Critérios próprios
    /// ("Prédio · …") separam vigas principais, secundárias, vigas em Y, pilares e contraventamento na troca pelo mais leve;
    /// as vigas ficam com a flecha L/350 de viga de piso (Tabela B.1). As quatro fachadas têm um pano por vão e pavimento,
    /// para o vento, que leva a pressão aos pilares e vigas do vão.
    /// </summary>
    public static EditCommand SteelBuilding(Vec3 origin, IReadOnlyList<double> spansX, IReadOnlyList<double> spansY, IReadOnlyList<double> heights,
        Section column, Section girder, Section secondary, Section brace, Material material, SupportType baseSupport, int secondaries = 2,
        IReadOnlyList<int>? bracedX = null, IReadOnlyList<int>? bracedY = null, DeckSlab? deck = null)
    {
        if (heights is null || heights.Count == 0)
            throw new ArgumentException("O prédio precisa de pelo menos um pavimento.");
        if (secondaries < 0)
            throw new ArgumentException("O número de vigas secundárias não pode ser negativo.");
        Positive("Vãos e alturas precisam ser números positivos.", heights);
        _ = GridPoints(origin, spansX, spansY); // confere os vãos
        var (xs, ys, zs) = (Cumulative(spansX), Cumulative(spansY), Cumulative(heights));
        bracedX ??= [spansX.Count / 2];
        bracedY ??= [spansY.Count / 2];
        if (bracedX.Concat(bracedY).Any(i => i < 0) || bracedX.Any(i => i >= spansX.Count) || bracedY.Any(i => i >= spansY.Count))
            throw new ArgumentException("Vão contraventado fora da malha.");
        Vec3 P(double x, double y, double z) => origin + new Vec3(x, y, z);

        return new EditCommand("edit.generateSteelBuilding", d =>
        {
            var groups = new Dictionary<string, List<int>>();
            var pieces = new List<List<int>>();
            int Add(Vec3 a, Vec3 b, Section s, MemberKind kind, MemberRole role, string group)
            {
                var id = d.NextMemberId;
                d = DrawEdits.AddMember(a, b, s, material, kind, role).Apply(d);
                (groups.TryGetValue(group, out var list) ? list : groups[group] = []).Add(id);
                return id;
            }

            var secondaryX = new List<double>();
            for (var i = 0; i < spansX.Count; i++)
                for (var k = 1; k <= secondaries; k++)
                    secondaryX.Add(xs[i] + spansX[i] * k / (secondaries + 1));
            for (var j = 0; j < heights.Count; j++)
            {
                var z = zs[j + 1];
                foreach (var y in ys)
                    foreach (var x in xs)
                        Add(P(x, y, zs[j]), P(x, y, z), column, MemberKind.Frame, MemberRole.Column, "Prédio · pilares");
                // Principais em X, divididas nas secundárias: uma peça por vão, rotulada nos pilares.
                foreach (var y in ys)
                    for (var i = 0; i < spansX.Count; i++)
                    {
                        var stations = secondaryX.Where(x => x > xs[i] && x < xs[i + 1]).Prepend(xs[i]).Append(xs[i + 1]).ToList();
                        var piece = Enumerable.Range(0, stations.Count - 1)
                            .Select(k => Add(P(stations[k], y, z), P(stations[k + 1], y, z), girder, MemberKind.Frame, MemberRole.Beam, "Prédio · vigas principais")).ToList();
                        pieces.Add(piece);
                    }

                foreach (var x in xs)
                    for (var i = 0; i < spansY.Count; i++)
                        pieces.Add([Add(P(x, ys[i], z), P(x, ys[i + 1], z), girder, MemberKind.Frame, MemberRole.Beam, "Prédio · vigas em Y")]);
                foreach (var x in secondaryX)
                    for (var i = 0; i < spansY.Count; i++)
                        pieces.Add([Add(P(x, ys[i], z), P(x, ys[i + 1], z), secondary, MemberKind.Frame, MemberRole.Beam, "Prédio · vigas secundárias")]);
                foreach (var i in bracedX.Distinct())
                    foreach (var y in new[] { ys[0], ys[^1] })
                    {
                        Add(P(xs[i], y, zs[j]), P(xs[i + 1], y, z), brace, MemberKind.Frame, MemberRole.Brace, "Prédio · contraventamento");
                        Add(P(xs[i + 1], y, zs[j]), P(xs[i], y, z), brace, MemberKind.Frame, MemberRole.Brace, "Prédio · contraventamento");
                    }

                foreach (var i in bracedY.Distinct())
                    foreach (var x in new[] { xs[0], xs[^1] })
                    {
                        Add(P(x, ys[i], zs[j]), P(x, ys[i + 1], z), brace, MemberKind.Frame, MemberRole.Brace, "Prédio · contraventamento");
                        Add(P(x, ys[i + 1], zs[j]), P(x, ys[i], z), brace, MemberKind.Frame, MemberRole.Brace, "Prédio · contraventamento");
                    }
            }

            var members = d.Members;
            // Vigas rotuladas nas pontas (a principal, nas pontas da peça), travadas nas secundárias; X rotulado.
            foreach (var p in pieces)
            {
                // Torção solta no início: a ligação de alma não leva torção (senão o giro da principal torce a secundária).
                members = members.SetItem(p[0], members[p[0]].WithConnections(new EndConnection(Mx: 0, My: 0, Mz: 0), members[p[0]].ConnectionAtEnd));
                members = members.SetItem(p[^1], members[p[^1]].WithConnections(members[p[^1]].ConnectionAtStart, EndConnection.Pinned));
                if (p.Count > 1)
                {
                    var cuts = p.Take(p.Count - 1).Select((_, k) => p.Take(k + 1).Sum(id => members[id].Length)).ToList();
                    foreach (var id in p)
                        members = members.SetItem(id, members[id].With(design: (members[id].Design ?? new MemberDesign { Role = MemberRole.Beam }) with
                        {
                            LateralBuckling = new LateralBuckling { Top = new FlangeBracing { BracePositions = cuts } },
                        }));
                }
            }

            foreach (var id in groups.GetValueOrDefault("Prédio · contraventamento", []))
                members = members.SetItem(id, members[id].WithConnections(EndConnection.Pinned, EndConnection.Pinned));

            // Critérios: flecha de viga de piso e, com laje mista, as chaves da viga mista.
            string F(double v) => v.ToString(CultureInfo.InvariantCulture);
            IReadOnlyDictionary<string, string>? Composite(int kind) => deck is null ? null : new Dictionary<string, string>
            {
                ["composite.slab.thickness"] = F(deck.TopThickness),
                ["composite.slab.fck"] = F(deck.Fck),
                ["composite.slab.kind"] = F(kind),
                ["composite.slab.formHeight"] = F(deck.FormHeight),
                ["composite.stud.diameter"] = F(deck.StudDiameter),
                ["composite.stud.fu"] = F(deck.StudFu),
                ["composite.shored"] = "false",
            };
            var floor = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(350) } };
            // Fôrma com nervuras ao longo de X: perpendiculares às secundárias e às vigas em Y, paralelas às principais.
            var criteria = new (string Name, MemberDesign Design, IReadOnlyDictionary<string, string>? Options, double Spacing)[]
            {
                ("Prédio · vigas principais", floor, Composite(3), spansY.Average()),
                ("Prédio · vigas em Y", floor, Composite(2), spansX.Average() / (secondaries + 1)),
                ("Prédio · vigas secundárias", floor, Composite(2), spansX.Average() / (secondaries + 1)),
                ("Prédio · pilares", new MemberDesign { Role = MemberRole.Column }, null, 0),
                ("Prédio · contraventamento", new MemberDesign { Role = MemberRole.Brace }, null, 0),
            };
            foreach (var c in criteria.Where(c => groups.ContainsKey(c.Name)))
            {
                if (d.DesignCriteria.All(x => !string.Equals(x.Name, c.Name, StringComparison.OrdinalIgnoreCase)))
                    d = d with { DesignCriteria = d.DesignCriteria.Add(new DesignCriterion(c.Name, material.Kind, c.Design) { Options = c.Options }) };
                foreach (var id in groups[c.Name])
                {
                    var m = members[id];
                    // Por barra: distância às vizinhas (largura efetiva) e conectores do apoio ao meio do vão (peça inteira).
                    var length = pieces.FirstOrDefault(p => p.Contains(id)) is { } p ? p.Sum(x => members[x].Length) : m.Length;
                    var own = deck is not null && c.Options is not null ? new Dictionary<string, string>
                    {
                        ["composite.beamSpacing"] = F(c.Spacing),
                        ["composite.stud.count"] = F((c.Name == "Prédio · vigas principais" ? 2 : 1) * Math.Max(1, Math.Floor(length / 2 / deck.StudSpacing))),
                    } : null;
                    members = members.SetItem(id, m.With(criterion: (new CriterionLink(c.Name)
                    {
                        Own = m.Design?.LateralBuckling?.Top?.BracePositions is { Count: > 0 } ? ["lateralBuckling.top"] : null,
                        Options = own,
                    }, m.Design)));
                }
            }

            d = d with { Members = members };
            foreach (var p in pieces.Where(p => p.Count > 1))
                d = PieceEdits.Create(PieceEdits.NextName(d), p).Apply(d);

            // Laje: diafragma rígido por piso e um pano de carga por vão, numa direção ao longo de X.
            for (var j = 1; j < zs.Count; j++)
            {
                var level = d.Nodes.Values.Where(n => Math.Abs(n.Z - (origin.Z + zs[j])) < DrawEdits.MergeTolerance).ToList();
                d = d with { Diaphragms = d.Diaphragms.Add(new RigidDiaphragm($"Piso {j}", level)) };
                for (var a = 0; a < spansX.Count; a++)
                    for (var b = 0; b < spansY.Count; b++)
                        d = PanelEdits.Add([P(xs[a], ys[b], zs[j]), P(xs[a + 1], ys[b], zs[j]), P(xs[a + 1], ys[b + 1], zs[j]), P(xs[a], ys[b + 1], zs[j])],
                            PanelDistribution.OneWay, new Vec3(1, 0, 0), null, 0).Apply(d);
            }

            // Fachadas: um pano por vão e pavimento nas quatro faces, para o vento (WindEdits.EnvelopePanels deixa de fora os
            // pisos internos). A pressão vai aos pilares e vigas do vão; o contraventamento no plano da fachada não recebe.
            void Facade(IReadOnlyList<Vec3> outline)
            {
                d = PanelEdits.Add(outline, PanelDistribution.TwoWay, null, null, 0).Apply(d);
                var id = d.LoadPanels.Keys.Max();
                var only = InPlane(d, outline).Where(m => m.Design?.Role is MemberRole.Column or MemberRole.Beam).Select(m => m.Id).ToList();
                d = d with { LoadPanels = d.LoadPanels.SetItem(id, d.LoadPanels[id] with { Members = only }) };
            }

            for (var j = 0; j < heights.Count; j++)
            {
                foreach (var y in new[] { ys[0], ys[^1] })
                    for (var a = 0; a < spansX.Count; a++)
                        Facade([P(xs[a], y, zs[j]), P(xs[a + 1], y, zs[j]), P(xs[a + 1], y, zs[j + 1]), P(xs[a], y, zs[j + 1])]);
                foreach (var x in new[] { xs[0], xs[^1] })
                    for (var b = 0; b < spansY.Count; b++)
                        Facade([P(x, ys[b], zs[j]), P(x, ys[b + 1], zs[j]), P(x, ys[b + 1], zs[j + 1]), P(x, ys[b], zs[j + 1])]);
            }

            var bases = ys.SelectMany(y => xs.Select(x => DrawEdits.NodeAt(d, P(x, y, 0))!.Id)).ToList();
            return DrawEdits.SetSupports(bases, baseSupport).Apply(d);
        }, spansX.Count * spansY.Count * heights.Count);
    }
}
