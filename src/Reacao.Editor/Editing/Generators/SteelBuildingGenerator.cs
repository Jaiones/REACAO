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
public sealed record DeckSlab(double FormHeight, double TopThickness, double Fck, double StudDiameter = 0.019, double StudFu = 415, double StudSpacing = 0.3)
{
    /// <summary>
    /// Vibração do piso (Anexo I da NBR 8800:2024): razão de amortecimento β (soma das parcelas da Tabela I.2) e aceleração de
    /// pico-limite em m/s² (Tabela I.3). Zero: vibração não verificada.
    /// </summary>
    public double Damping { get; init; }

    /// <inheritdoc cref="Damping"/>
    public double PeakLimit { get; init; }
}

public static partial class GeneratorEdits
{
    /// <summary>
    /// Desaprumo h/333 como força nocional (ABNT NBR 8800:2024, 4.10.7.1.1): um caso de imperfeição em X e outro em Y para cada
    /// caso permanente ou variável que carrega peso (peso próprio ou cargas), fora o vento. As forças são refeitas a cada
    /// cálculo com os perfis e as cargas da hora (<c>ResultSet.Prepare</c>); a NBR 8681 as combina com os dois sinais no ELU.
    /// </summary>
    public static ModelDocument NotionalCases(ModelDocument d, double angle = 1.0 / 333)
    {
        var partial = CombinationEdits.PartialKeys(d);
        var sources = d.LoadCases.Where(c => !partial.Contains(c.Key) && c.Imperfection is null && c.WindOrigin is null && c.Nature is LoadNature.Permanent or LoadNature.Variable
            && (c.IncludeSelfWeight || !c.Loads.IsEmpty)).ToList();
        foreach (var c in sources)
            foreach (var (dir, letter) in new[] { (LoadDirection.GlobalX, "X"), (LoadDirection.GlobalY, "Y") })
                if (!d.LoadCases.Any(x => x.Imperfection is { } i && i.SourceKey == c.Key && i.Direction == dir))
                    d = d with
                    {
                        LoadCases = d.LoadCases.Add(new LoadCaseEntry(d.NextLoadCaseKey, $"Imperfeição {letter} ({c.Name})", false, 1.0, [])
                        {
                            Nature = c.Nature,
                            Occurrence = c.Occurrence,
                            Imperfection = new ImperfectionEntry(c.Key, dir, angle),
                        }),
                        NextLoadCaseKey = d.NextLoadCaseKey + 1,
                    };
        return d;
    }

    /// <summary>
    /// A laje de steel deck do prédio: a chapa do catálogo com a nervura mais perto da altura da fôrma, na espessura mais
    /// fina (a que a verificação adota), o concreto do f_ck e o peso da laje (fôrma, nervuras e concreto acima, kN/m²).
    /// </summary>
    internal static (SlabSystem System, Material Concrete, double Weight)? DeckSlabOf(DeckSlab deck)
    {
        var concrete = Reacao.Catalogs.CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(deck.Fck));
        // Só as chapas com a geometria no catálogo (sem ela não há inércia nem peso); empate na altura: a primeira da lista.
        if (Reacao.Catalogs.Slabs.SlabCatalog.Embedded.SteelDecks.Where(s => s.Thicknesses.Count > 0)
                .Select(s => (Sheet: s, K: Reacao.Codes.Nbr.DeckSlabStiffness.Of(s, s.Thicknesses.Min(), deck.TopThickness, concrete.ElasticModulus, concrete.UnitWeight)))
                .Where(t => t.K is not null).MinBy(t => Math.Abs(t.Sheet.RibHeight - deck.FormHeight * 1000)) is not ({ } sheet, { } k))
            return null;
        var system = new SlabSystem(SlabType.SteelDeck)
        {
            Direction = new Vector3(1, 0, 0), Topping = deck.TopThickness, Product = sheet.Designation, Composite = true,
            InertiaPerMeter = k.Inertia, SelfWeight = k.WeightWithoutTopping,
        };
        return (system, concrete, k.WeightWithoutTopping + deck.TopThickness * concrete.UnitWeight);
    }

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

            // X do contraventamento rotulado nas pontas (treliça): como pórtico, a cantoneira levava a flexão do peso próprio e o
            // momento dos nós (L 50 a 212 % no prédio da galeria, 26/12). Barra redonda só traciona, montada apertada, e cada X
            // vira par (quando as duas afrouxam, metade da rigidez em cada uma, como no galpão).
            var round = Catalog.ProfileFamilies.Of(brace)?.Current.Shape == Reacao.Catalogs.Profiles.ProfileShape.RoundBar;
            var braceKind = round ? MemberKind.Bracing : MemberKind.Truss;
            var xPairs = new List<(int, int)>();
            // Pé do tirante que atravessa a alma do pilar (fachadas em Y) num nó acima da placa de base, onde cabem a arruela e a
            // porca (como no galpão). Nas fachadas em X ele chega na mesa e vai soldado numa cartela, no nível da base.
            var foot = round ? BraceFoot : 0;
            var braced = bracedY.SelectMany(i => new[] { (xs[0], ys[i]), (xs[0], ys[i + 1]), (xs[^1], ys[i]), (xs[^1], ys[i + 1]) }).ToHashSet();
            var footed = new List<int[]>();
            var secondaryX = new List<double>();
            for (var i = 0; i < spansX.Count; i++)
                for (var k = 1; k <= secondaries; k++)
                    secondaryX.Add(xs[i] + spansX[i] * k / (secondaries + 1));
            for (var j = 0; j < heights.Count; j++)
            {
                var z = zs[j + 1];
                foreach (var y in ys)
                    foreach (var x in xs)
                    {
                        int Lift(double a, double b) => Add(P(x, y, a), P(x, y, b), column, MemberKind.Frame, MemberRole.Column, "Prédio · pilares");
                        if (j == 0 && round && braced.Contains((x, y)))
                            footed.Add([Lift(0, foot), Lift(foot, z)]);
                        else
                            Lift(zs[j], z);
                    }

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
                var low = j == 0 ? foot : zs[j];
                foreach (var i in bracedX.Distinct())
                    foreach (var y in new[] { ys[0], ys[^1] })
                    {
                        xPairs.Add((Add(P(xs[i], y, zs[j]), P(xs[i + 1], y, z), brace, braceKind, MemberRole.Brace, "Prédio · contraventamento"),
                            Add(P(xs[i + 1], y, zs[j]), P(xs[i], y, z), brace, braceKind, MemberRole.Brace, "Prédio · contraventamento")));
                    }

                foreach (var i in bracedY.Distinct())
                    foreach (var x in new[] { xs[0], xs[^1] })
                    {
                        xPairs.Add((Add(P(x, ys[i], low), P(x, ys[i + 1], z), brace, braceKind, MemberRole.Brace, "Prédio · contraventamento"),
                            Add(P(x, ys[i + 1], low), P(x, ys[i], z), brace, braceKind, MemberRole.Brace, "Prédio · contraventamento")));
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
            var slab = deck is null ? null : DeckSlabOf(deck);
            IReadOnlyDictionary<string, string>? Composite(int kind)
            {
                if (deck is null)
                    return null;
                var o = new Dictionary<string, string>
                {
                    ["composite.slab.thickness"] = F(deck.TopThickness),
                    ["composite.slab.fck"] = F(deck.Fck),
                    ["composite.slab.kind"] = F(kind),
                    ["composite.slab.formHeight"] = F(deck.FormHeight),
                    ["composite.stud.diameter"] = F(deck.StudDiameter),
                    ["composite.stud.fu"] = F(deck.StudFu),
                    ["composite.shored"] = "false",
                    // Não escorada: contraflecha do peso próprio e do concreto fresco (δ_0 da Tabela B.1), só onde a flecha pede.
                    ["composite.camberFresh"] = "true",
                    // Armadura da laje que cruza a viga (L.5.3.4 a L.5.3.6); sem ela a ficha pede a armadura como pendência. Tela
                    // Q 138 (1,38 cm²/m) sobre as secundárias; na principal, com as nervuras paralelas e o dobro de conectores,
                    // barras de costura φ 8 c/ 15 (3,35 cm²/m; a galeria pede 2,97).
                    ["composite.slab.transverseSteel"] = kind == 3 ? "3.35" : "1.38",
                };
                // Vibração: largura do piso na direção das principais (n_p·L_p, o prédio ao longo de X); a massa sai das cargas.
                if (deck.Damping > 0 && deck.PeakLimit > 0)
                {
                    // Massa da laje lançada como placa (a carga em casca não chega à barra): peso da laje mais 0,1 da
                    // sobrecarga de 2,5 kN/m² que a tela põe nos pisos (I.1.5, ψ = 0,1), por g.
                    if (slab is not null && kind == 2)
                        o["vibration.floorMass"] = F(Math.Round((slab.Value.Weight + 0.1 * 2.5) * 1000 / 9.81, 1));
                    o["vibration.floorWidth"] = F(spansX.Sum());
                    o["vibration.damping"] = F(deck.Damping);
                    o["vibration.peakLimit"] = F(deck.PeakLimit);
                }

                return o;
            }
            var floor = new MemberDesign { Role = MemberRole.Beam, Deflection = new DeflectionLimits { Total = new DeflectionLimit(350) } };
            // Fôrma com nervuras ao longo de X: perpendiculares às secundárias e às vigas em Y, paralelas às principais.
            var criteria = new (string Name, MemberDesign Design, IReadOnlyDictionary<string, string>? Options, double Spacing)[]
            {
                ("Prédio · vigas principais", floor, Composite(3), spansY.Average()),
                ("Prédio · vigas em Y", floor, Composite(2), spansX.Average() / (secondaries + 1)),
                ("Prédio · vigas secundárias", floor, Composite(2), spansX.Average() / (secondaries + 1)),
                ("Prédio · pilares", new MemberDesign { Role = MemberRole.Column }, null, 0),
                ("Prédio · contraventamento", new MemberDesign { Role = MemberRole.Brace, Pretensioned = round }, null, 0),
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
            if (round)
                foreach (var (a, b) in xPairs.Where(x => BracingEdits.IsValidPair(d, x.Item1, x.Item2)))
                    d = BracingEdits.Pair(a, b).Apply(d);
            else // cantoneira ou perfil que comprime: diagonais ligadas no cruzamento (flambagem pela regra do X no dimensionamento)
                foreach (var (a, b) in xPairs)
                    d = BracingEdits.JoinCrossing(a, b).Apply(d);
            foreach (var p in pieces.Where(p => p.Count > 1).Concat<IReadOnlyList<int>>(footed))
                d = PieceEdits.Create(PieceEdits.NextName(d), p).Apply(d);

            // Laje: diafragma rígido por piso e, com steel deck, a laje mista lançada no contorno do piso (nervuras ao longo de
            // X, faixas biapoiadas nas secundárias): o peso do concreto e da fôrma entra no peso próprio e a laje é verificada
            // (Anexo Q). Antes ficava um pano de carga por vão, sem o peso da laje em caso nenhum. Sem deck, os panos.
            for (var j = 1; j < zs.Count; j++)
            {
                var level = d.Nodes.Values.Where(n => Math.Abs(n.Z - (origin.Z + zs[j])) < DrawEdits.MergeTolerance).ToList();
                d = d with { Diaphragms = d.Diaphragms.Add(new RigidDiaphragm($"Piso {j}", level)) };
                if (slab is { } sl)
                {
                    // Uma laje por vão, como os panos: o pilar fica no canto (sem punção falsa, N.3.1.4 é carga dentro da
                    // laje). Malha e faixas de 1 m: com 0,5 m e as faixas de 40 cm, o cálculo do prédio padrão ia de 7 a 166 s.
                    for (var a = 0; a < spansX.Count; a++)
                        for (var b = 0; b < spansY.Count; b++)
                        {
                            d = PlateEdits.AddPlate([P(xs[a], ys[b], zs[j]), P(xs[a + 1], ys[b], zs[j]), P(xs[a + 1], ys[b + 1], zs[j]), P(xs[a], ys[b + 1], zs[j])],
                                new PlateSpec(deck!.TopThickness, sl.Concrete, 1.0)).Apply(d);
                            var id = d.Plates.Keys.Max();
                            d = d with { Plates = d.Plates.SetItem(id, d.Plates[id] with { System = sl.System with { StripWidth = 1.0 } }) };
                        }
                    continue;
                }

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
            // P-Delta ligada: sem ela, pilar com N_Sd acima de 0,5·A·f_y fica com a pendência de 1ª ordem (NBR 8800:2024, 4.10.7.1.4 a).
            d = d with { Analysis = d.Analysis with { PDelta = d.Analysis.PDelta with { Enabled = true } } };
            return DrawEdits.SetSupports(bases, baseSupport).Apply(d);
        }, spansX.Count * spansY.Count * heights.Count);
    }
}
