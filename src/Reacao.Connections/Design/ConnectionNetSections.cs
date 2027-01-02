using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Furos das ligações gravadas no modelo para a área líquida efetiva da tração (NBR 8800:2024, 5.2.3 a 5.2.5): lê a
/// ligação na ponta da barra (modelos prontos pela genérica) e devolve uma linha de ruptura reta por seção com furos,
/// ℓ_c entre o primeiro e o último parafuso e, quando só a alma ou só as mesas do perfil I são ligadas, e_c do meio
/// perfil (U ou T) e A_c. Furo padrão (Tab. 14), porque o modelo não grava furo alargado nem alongado.
/// </summary>
public sealed class ConnectionNetSections(StructuralModel model) : INetSections, IFlangeBraces, IFlangeHoles
{
    /// <inheritdoc/>
    public IReadOnlyList<double> BottomBraces(int member) =>
        model.Members.FirstOrDefault(x => x.Id == member) is not { } m ? []
            : model.Connections.OfType<GenericConnection>()
                .Where(c => c.Template == nameof(PurlinTemplates.FlyBrace) && c.SupportingMember == member && (c.Node == m.Start.Id || c.Node == m.End.Id))
                .Select(c => c.Node == m.Start.Id ? 0.0 : m.Length).Distinct().ToList();

    /// <inheritdoc/>
    public IReadOnlyList<double> TopBraces(int member) =>
        model.Members.FirstOrDefault(x => x.Id == member) is not { } m ? []
            : model.Connections.OfType<GenericConnection>()
                .Where(c => c.Template == nameof(PurlinTemplates.SagRod) && (c.SupportingMember == member || c.OtherMembers?.Contains(member) == true) && (c.Node == m.Start.Id || c.Node == m.End.Id))
                .Select(c => c.Node == m.Start.Id ? 0.0 : m.Length).Distinct().ToList();

    /// <inheritdoc/>
    public IReadOnlyList<(double X, bool Positive, double Holes)> FlangeHoles(int member)
    {
        if (model.Members.FirstOrDefault(x => x.Id == member) is not { } m)
        {
            return [];
        }

        var r = m.LocalAxes();
        Vector3 Axis(int i) => new(r[i, 0], r[i, 1], r[i, 2]);
        var (along, web) = (Axis(0), Axis(m.Section.AxisOnLocalY == SectionAxis.Y ? 1 : 2));
        var start = new Vector3(m.Start.X, m.Start.Y, m.Start.Z);
        var rows = new List<(double X, bool Positive, double Holes)>();
        foreach (var c in model.Connections.Where(c => (c.Node == m.Start.Id || c.Node == m.End.Id)
            && (c.SupportingMember == member || c.SupportedMember == member || (c as GenericConnection)?.OtherMembers?.Contains(member) == true)))
        {
            GenericConnection g;
            try
            {
                g = c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c);
                if (!g.Operations.OfType<BoltOperation>().Any(b => b.Parts.Contains(-member)))
                {
                    continue;
                }

                g = ConnectionOperations.Prepared(model, g);
            }
            catch (ArgumentException)
            {
                continue;
            }

            // shortcut: linhas em zigue-zague contam cada seção reta, sem s²/(4g); ver quando algum modelo desencontrar os furos.
            rows.AddRange(Holes(g, m, c.Node).Where(h => !h.Web)
                .Select(h => (X: Vector3.Dot(h.P - start, along), Positive: Vector3.Dot(h.P - start, web) > 0,
                    Hole: Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(h.Diameter, HoleKind.Standard).Width)))
                .GroupBy(h => (Math.Round(h.X, 4), h.Positive))
                // Furo além do nó cai na barra seguinte: vale a ponta desta.
                .Select(s => (Math.Clamp(s.Key.Item1, 0, m.Length), s.Key.Positive, s.Sum(h => h.Hole))));
        }

        return rows;
    }

    /// <summary>Furos dos parafusos que atravessam a alma ou as mesas da barra, no espaço (perfil deitado: alma no z local).</summary>
    private List<(Vector3 P, bool Web, double Diameter)> Holes(GenericConnection g, Member m, int node)
    {
        var axes = ConnectionGeometry.Frame(model, node, new PartPlacement(m.Id, 0, 0, 0, PartPlane.XY));
        var (webNormal, flangeNormal) = m.Section.AxisOnLocalY == SectionAxis.Y ? (axes.N, axes.V) : (axes.V, axes.N);
        var holes = new List<(Vector3 P, bool Web, double Diameter)>();
        foreach (var b in g.Operations.OfType<BoltOperation>().Where(b => b.Parts.Contains(-m.Id)))
        {
            var f = ConnectionGeometry.Frame(model, node, b.At);
            var web = Math.Abs(Vector3.Dot(f.N, webNormal)) > 0.9;
            if (!web && Math.Abs(Vector3.Dot(f.N, flangeNormal)) <= 0.9)
            {
                continue;
            }

            var l = b.Layout;
            for (var i = 0; i < l.Rows; i++)
            {
                for (var j = 0; j < l.Columns; j++)
                {
                    holes.Add((f.Origin + f.U * ((j - (l.Columns - 1) / 2.0) * l.Gauge) + f.V * ((i - (l.Rows - 1) / 2.0) * l.Pitch), web, l.Diameter));
                }
            }
        }

        return holes;
    }

    /// <inheritdoc/>
    public NetSectionData? At(int member, bool atStart)
    {
        var m = model.Members.FirstOrDefault(x => x.Id == member);
        if (m is null)
        {
            return null;
        }

        var node = atStart ? m.Start.Id : m.End.Id;
        // Perna de cantoneira de torre: os parafusos das chapas de nó furam a aba da perna; a pior seção leva um furo de
        // cada face (a favor da segurança, como se ficassem na mesma altura). A perna segue pelo nó, então C_t = 1.
        var legBolts = model.Connections.OfType<GenericConnection>().Where(x => x.Node == node && x.SupportingMember == member)
            .Select(BracingTemplates.LegBoltsOf).OfType<BoltOperation>().ToList();
        if (legBolts.Count > 0 && BracingDesign.Section(m) is { Shape: BraceShape.Angle } leg)
        {
            return new NetSectionData(legBolts.Max(b => Nbr8800Connections.Hole(b.Layout.Diameter, HoleKind.Standard).Width),
                [new NetChain(legBolts.Select(_ => leg.Thickness).ToList(), [])]);
        }

        // O banzo U do nó soldado da treliça (que apoia as barras de alma) leva a força pelo nó, também sem ser "levado".
        var c = model.Connections.FirstOrDefault(x => x.Node == node && Carries(x, member))
            ?? model.Connections.OfType<GenericConnection>().FirstOrDefault(x => x.Node == node && x.SupportingMember == member && x.Template == nameof(BracingTemplates.ChannelJoint))
            // Ponta em que a barra termina apoiando as outras (topo do pilar com o banzo e a cartela soldados nele): a força
            // dela passa por essas ligações, com os furos e as soldas que elas põem nela.
            ?? (Continues(m, node) ? null : model.Connections.FirstOrDefault(x => x.Node == node && x.SupportingMember == member && !Attached(x)));
        if (c is GenericConnection { Template: nameof(PurlinTemplates.Cleat) or nameof(PurlinTemplates.Lap) } pc)
        {
            return Purlin(model, pc, m);
        }

        // Terça I parafusada pela mesa: dois furos numa seção só, só uma mesa ligada (C_t = A_c/A_g).
        if (c is GenericConnection fp && PurlinTemplates.ReadFlange(model, fp).FirstOrDefault(r => r.Purlin.Id == member) is { Layout: { } flange }
            && (ConnectionChecks.Dimension(m, "d"), ConnectionChecks.Dimension(m, "bf"), ConnectionChecks.Dimension(m, "tf")) is ({ } pd, { } pb, { } pt))
        {
            return new NetSectionData(Nbr8800Connections.Hole(flange.Diameter, HoleKind.Standard).Width, [new NetChain([pt, pt], [])], flange.EndDistance, pd / 2, pb * pt);
        }

        // Nó soldado de tubo: a diagonal é soldada em todo o contorno no banzo, todos os elementos ligados (5.2.5, C_t = 1).
        if (c is GenericConnection tj && BracingTemplates.ReadTubeJoint(model, tj) is { } joint && joint.Braces.Any(b => b.Brace.Id == member))
        {
            return new NetSectionData(0, [], Welded: true, Tube: true);
        }

        if (c is GenericConnection bc && Brace(bc, member) is { } brace)
        {
            return brace;
        }

        // Diagonal parafusada direto na mesa ou na aba da peça (sem cartela): a mesma linha de furos da cartela.
        if (c is GenericConnection dc && BracingTemplates.ReadDirect(model, dc) is { Section: var ds, Layout: var dl } direct && direct.Brace.Id == member)
        {
            return new NetSectionData(Nbr8800Connections.Hole(dl.Diameter, HoleKind.Standard).Width, Enumerable.Repeat(new NetChain([ds.Thickness], []), dl.Bolts).ToList(),
                dl.Bolts > 1 ? (dl.Bolts - 1) * dl.Pitch : null, ds.Shape == BraceShape.Flat ? null : ds.Eccentricity, ds.Width * ds.Thickness) { BoltDiameter = dl.Diameter };
        }

        // Nó soldado de treliça de U: a barra de alma passa a força pelas duas abas soldadas na borda das abas do banzo,
        // soldas transversais a ela, como em ChannelJointDesign (NBR 14762, 9.6.2: A_n das abas, C_t = 1); o banzo, que segue
        // pelo nó, e a ponta do banzo soldada em todo o contorno no pilar ficam sem furo e com todos os elementos ligados.
        if (c is GenericConnection cj && BracingTemplates.ReadChannelJoint(model, cj) is { } nest)
        {
            // Com chapas prolongando as abas, a solda é longitudinal e a seção inteira conta, com o C_t de ChannelJointDesign.
            if (BracingTemplates.ReadChannelPlate(model, cj) is { } extension && nest.Webs.FirstOrDefault(w => w.Brace.Id == member) is { Brace: { } lapped, Web: { } bead }
                && BracingDesign.Section(m) is { } us && BracingTemplates.ChannelNotchWeld(model, cj, nest.Chord, lapped, extension.Height) is { } notch)
            {
                return new NetSectionData(0, [], ConnectedArea: us.Area * new ChannelWebForce(member, us, m.Material, 1, bead, 0, 0) { Notch = notch.NotchLength }.NetCoefficient, Welded: true);
            }

            return nest.Webs.Any(w => w.Brace.Id == member) && BracingDesign.Section(m) is { } ws
                ? new NetSectionData(0, [], ConnectedArea: 2 * ws.Depth * ws.Thickness, Welded: true)
                : new NetSectionData(0, [], Welded: true);
        }

        if (c is GenericConnection ce && BracingTemplates.ReadChannelEnd(model, ce) is { } end && end.Chord.Id == member)
        {
            return new NetSectionData(0, [], Welded: true);
        }

        // Viga U na chapa de cisalhamento: só a alma ligada, como a terça na chapa de apoio.
        if (c is ShearPlateConnection { Bolts: var sb } && WebShape.Of(m) is { Channel: true } && PurlinDesign.Section(m) is { } channel)
        {
            return PurlinDesign.Net(channel, sb.Rows, sb.Columns, sb.Diameter, sb.Pitch, sb.Gauge);
        }

        if (c is null || ConnectionChecks.Dimension(m, "d") is not { } d || ConnectionChecks.Dimension(m, "bf") is not { } bf
            || ConnectionChecks.Dimension(m, "tf") is not { } tf || ConnectionChecks.Dimension(m, "tw") is not { } tw)
        {
            return null;
        }

        GenericConnection g;
        try
        {
            g = ConnectionOperations.Prepared(model, c as GenericConnection ?? ConnectionTemplates.ToGeneric(model, c));
        }
        catch (ArgumentException)
        {
            return null;
        }

        var along = ConnectionGeometry.Frame(model, node, new PartPlacement(member, 0, 0, 0, PartPlane.XY)).U;
        var holes = Holes(g, m, node).Select(h => (Along: Vector3.Dot(h.P, along), T: h.Web ? tw : tf, h.Web, h.Diameter)).ToList();
        var welded = g.Operations.OfType<WeldOperation>().Any(w => w.Part == -member || (w.TargetIsMember && w.Target == member));
        if (holes.Count == 0)
        {
            return welded ? new NetSectionData(0, [], Welded: true) : null;
        }

        var chains = holes.GroupBy(h => Math.Round(h.Along, 4)).Select(s => new NetChain(s.Select(h => h.T).ToList(), [])).ToList();
        var span = holes.Max(h => h.Along) - holes.Min(h => h.Along);
        var (webOnly, flangesOnly) = (holes.All(h => h.Web), holes.All(h => !h.Web));
        var hw = d - 2 * tf;
        // e_c do meio perfil ao plano da ligação: U (corte pela alma) ou T (corte a meia altura, plano na face da mesa).
        double? ec = webOnly ? (bf * tf * bf / 4 + tw / 2 * hw * tw / 4) / (bf * tf + tw / 2 * hw)
            : flangesOnly ? (bf * tf * tf / 2 + tw * hw / 2 * (tf + hw / 4)) / (bf * tf + tw * hw / 2)
            : null;
        double? connected = webOnly ? tw * hw : flangesOnly ? 2 * bf * tf : null;
        return new NetSectionData(holes.Max(h => Nbr8800Connections.Hole(h.Diameter, HoleKind.Standard).Width), chains,
            span > 1e-9 ? span : null, ec, connected);
    }

    /// <summary>
    /// Diagonal de cantoneira, U ou barra chata na cartela (modelos prontos de contraventamento): um furo por seção na
    /// linha de parafusos ao longo da diagonal, ℓ_c do primeiro ao último parafuso (ou o cordão, se soldada) e e_c da
    /// seção lida, com a aba ligada como A_c (5.2.5-c). O perfil I emendado segue pelo caminho do I.
    /// Tubo: o rasgo da chapa (ou da cartela) tira 2·t·(t_chapa + 2 mm) por chapa e o C_t é o de 5.2.5-d com ℓ_c do rasgo,
    /// como na verificação da cartela.
    /// shortcut: a barra chata soldada fica com C_t = 1 em vez do C_t de chapa (5.2.5-e); levar para cá quando
    /// NetSectionData aceitar esse caso.
    /// </summary>
    private NetSectionData? Brace(GenericConnection c, int member)
    {
        var read = c.Template is null ? null : BracingTemplates.ReadAll(model, c).FirstOrDefault(r => r.Brace.Id == member);
        if (read is not { Section: var s, Layout: var l } || s.Shape == BraceShape.ISection)
        {
            return null;
        }

        if (s.Tube)
        {
            // Mesmo rasgo de BracingDesign.Check: furo "broqueado" com a folga de 2 mm já somada, um corte em cada parede.
            var tabbed = !l.Welded;
            var tabs = tabbed && l.Sandwich ? 2 : 1;
            var slot = (tabbed ? l.Tab : l.Gusset) + 0.002;
            return new NetSectionData(slot, [new NetChain(Enumerable.Repeat(s.Thickness, 2 * tabs).ToList(), [])], l.WeldLength, s.Eccentricity,
                Drilled: true, Tube: true);
        }

        double? ec = s.Shape is BraceShape.Flat or BraceShape.RoundBar ? null : s.Eccentricity;
        // Torre: as barras do nó em mais de um plano (as duas faces da perna de cantoneira).
        var here = model.Members.Where(x => x.Start.Id == c.Node || x.End.Id == c.Node).ToList();
        var space = here.Count > 2 && !BracingTemplates.Coplanar(here, c.Node);
        if (l.Welded)
        {
            return new NetSectionData(0, [], l.WeldLength, ec, Math.Min(s.Area, s.Width * s.Thickness), Welded: true) { SpaceTruss = space };
        }

        var chains = Enumerable.Repeat(new NetChain([s.Thickness], []), l.Bolts).ToList();
        return new NetSectionData(Nbr8800Connections.Hole(l.Diameter, HoleKind.Standard).Width, chains,
            l.Bolts > 1 ? (l.Bolts - 1) * l.Pitch : null, ec, s.Width * s.Thickness) { SpaceTruss = space };
    }

    /// <summary>
    /// Terça na chapa de apoio ou no transpasse (<see cref="PurlinTemplates"/>): os parafusos da alma ficam numa seção
    /// transversal (uma coluna, linhas pela altura da alma), então a pior seção leva a linha com mais furos e o C_t sai da
    /// chapa equivalente da NBR 14762 (9.6.2), com g = passo das linhas. Soldada na chapa: só a alma ligada, com ℓ_c = filete
    /// e x = da face da alma ao centroide. Nulo quando a terça não é de catálogo.
    /// </summary>
    private static NetSectionData? Purlin(StructuralModel model, GenericConnection c, Member m)
    {
        if (PurlinDesign.Section(m) is not { } s)
        {
            return null;
        }

        var bolts = c.Operations.OfType<BoltOperation>().Where(b => b.Parts.Contains(-m.Id)).ToList();
        if (bolts.Count == 0)
        {
            var weld = c.Operations.OfType<WeldOperation>().FirstOrDefault(w => w.TargetIsMember && w.Target == m.Id);
            return weld is null ? null : new NetSectionData(0, [], weld.Weld.Length, s.Eccentricity, Welded: true);
        }

        var worst = bolts.MaxBy(b => b.Layout.Rows * b.Layout.Columns)!.Layout;
        var hole = Nbr14762Connections.Hole(worst.Diameter, HoleKind.Standard).Width;
        // Transpasse: a força passa de uma terça à outra pelas linhas de parafusos ao longo do transpasse (na chapa e nas
        // duas pontas), com só a alma ligada (NBR 14762, 9.6.2, perfis parafusados): C_t = 1 − 1,2·x/L, L entre as linhas
        // das pontas. Não é o caso dos parafusos numa seção só, que vale na terça que termina na chapa.
        if (c.Template == nameof(PurlinTemplates.Lap) && PurlinTemplates.ReadLap(model, c) is { } lap && lap.Lap - 2 * lap.Cleat.EndDistance > 0)
            return new NetSectionData(hole, [new NetChain(Enumerable.Repeat(s.Thickness, worst.Rows).ToList(), [])], lap.Lap - 2 * lap.Cleat.EndDistance, s.Eccentricity) { BoltDiameter = worst.Diameter };
        return PurlinDesign.Net(s, worst.Rows, worst.Columns, worst.Diameter, worst.Pitch, worst.Gauge);
    }

    /// <summary>
    /// Peça presa na barra sem levar a força normal dela (corrente, mão-francesa, terça na chapa ou no transpasse, terça de
    /// tubo, montante de guarda-corpo): na viga da cumeeira, a ligação da ponta é a outra (cumeeira, emenda).
    /// </summary>
    private static bool Attached(SteelConnection c) => c is GenericConnection
    {
        Template: nameof(PurlinTemplates.SagRod) or nameof(PurlinTemplates.FlyBrace) or nameof(PurlinTemplates.Cleat) or nameof(PurlinTemplates.Lap) or nameof(PurlinTemplates.FlangePurlin) or nameof(PurlinTemplates.FlangeSeat) or nameof(PurlinTemplates.FlangeInfill)
            or nameof(BracingTemplates.TubePurlin) or nameof(BracingTemplates.RailPost) or nameof(BracingTemplates.RailPostSide),
    };

    /// <summary>Outra barra segue alinhada com esta pelo nó.</summary>
    private bool Continues(Member m, int node)
    {
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        Vector3 Away(Member x) => (x.Start.Id == node ? P(x.End) - P(x.Start) : P(x.Start) - P(x.End)).Normalized();
        return model.Members.Any(x => x.Id != m.Id && (x.Start.Id == node || x.End.Id == node) && Vector3.Dot(Away(m), Away(x)) < -0.99);
    }

    /// <summary>A barra leva a força pela ligação: a apoiada, as adicionais e, na emenda (barras alinhadas), a que apoia.</summary>
    private bool Carries(SteelConnection c, int member)
    {
        // A corrente e a mão-francesa listam nas outras a continuação da terça ou da viga que as apoia: essa não passa por elas.
        if (c is GenericConnection { Template: nameof(PurlinTemplates.SagRod) or nameof(PurlinTemplates.FlyBrace) } a && member != a.SupportedMember
            && model.Members.FirstOrDefault(x => x.Id == member)?.Section.Name == model.Members.FirstOrDefault(x => x.Id == a.SupportingMember)?.Section.Name)
        {
            return false;
        }

        if (member == c.SupportedMember || (c as GenericConnection)?.OtherMembers?.Contains(member) == true || c is SpliceConnection && member == c.SupportingMember)
        {
            return true;
        }

        if (member != c.SupportingMember || model.Members.FirstOrDefault(x => x.Id == c.SupportedMember) is not { } other)
        {
            return false;
        }

        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        Vector3 Away(Member x) => (x.Start.Id == c.Node ? P(x.End) - P(x.Start) : P(x.Start) - P(x.End)).Normalized();
        return Vector3.Dot(Away(model.Members.First(x => x.Id == member)), Away(other)) < -0.99;
    }
}
