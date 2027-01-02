using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Forças transversais localizadas nas mesas do perfil I em pé (NBR 8800:2024, 5.7), achadas nos nós das pontas da barra:
/// viga apoiada sobre apoio ou sobre pilar, pilar nascendo sobre viga, terça sobre viga e, na barra vertical, as mesas
/// das vigas que chegam com momento à mesa do pilar (joelho), com o painel da alma (5.7.7). Onde a alma não passa,
/// indica o par de enrijecedores (5.7.9). A chapa estendida, o joelho com mísula e a cumeeira com mísula modelados na
/// mesa do pilar já verificam a alma e o painel na ligação (frente Ligações): ali a barra só recebe nota.
/// </summary>
internal static class LocalForcesAtNodes
{
    /// <summary>Modelos prontos de ligação que verificam a alma do pilar (EndPlateMomentDesign.Templates).</summary>
    private static readonly string[] ConnectionChecked = ["ExtendedEndPlate", "HaunchedKnee", "ApexHaunch"];

    private static readonly double[] Plates = [0.0063, 0.008, 0.0095, 0.0125, 0.016, 0.019, 0.0224, 0.025, 0.0315, 0.0375, 0.050];

    /// <summary>Força numa mesa: combinação, valor, se comprime, ℓ_n, distância à ponta, de onde vem e a altura ± em torno do nó (mesas da viga; 0 no nó).</summary>
    private sealed record FlangeLoad(string Combination, double Force, bool Compression, double Bearing, double EndDistance, double Station, string Source, bool Restrained, double Level = 0);

    public static (List<MemberCheck> Checks, List<CriteriaIssue> Notes) Check(
        StructuralModel model, Member b, ISection s, SteelGrade g, IDesignForces forces, IReadOnlyList<string> ultimate, double bearingLength,
        Func<Section, ISection?> iOf)
    {
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        var axes = b.LocalAxes();
        double[] xb = [axes[0, 0], axes[0, 1], axes[0, 2]], yb = [axes[1, 0], axes[1, 1], axes[1, 2]], wb = [axes[2, 0], axes[2, 1], axes[2, 2]];
        var vertical = Math.Abs(xb[2]) > 0.7;
        var loads = new List<FlangeLoad>();
        var panel = new List<(string C, double V, double N, double X)>();
        var pairs = new List<(string C, double F, double X, double EndDistance, double Level)>();

        foreach (var (node, atStart) in new[] { (b.Start, true), (b.End, false) })
        {
            var x = atStart ? 0 : b.Length;
            var others = model.Members.Where(a => a.Id != b.Id && (a.Start.Id == node.Id || a.End.Id == node.Id)).ToList();
            // Barra contínua no nó (outra barra alinhada): a força fica longe da ponta física.
            var endDistance = others.Any(a => Math.Abs(Dot(Axis(a), xb)) > 0.99) ? double.PositiveInfinity : 0;
            if (vertical)
            {
                Knee(model, b, node, atStart, x, endDistance, others, wb, forces, ultimate, iOf, loads, panel, pairs, notes);
                continue;
            }

            // Barras no plano da alma, perpendiculares à mesa (pilar sob a viga, pilar nascendo sobre ela), só com a viga
            // contínua no nó e o pilar de um lado só: viga que termina no pilar (mesmo no topo) ou pilar contínuo dos dois
            // lados é o nó de pórtico, com a viga chegando à lateral do pilar (joelho, verificado no pilar).
            var normal = others.Where(a => Math.Abs(Dot(Axis(a), wb)) > 0.9).ToList();
            if (double.IsPositiveInfinity(endDistance) && normal.Select(a => Math.Sign(Dot(Far(a, node), wb))).Distinct().Count() == 1)
            {
                foreach (var a in normal)
                    foreach (var c in ultimate)
                        if (Action(a, node, forces, c) is { } f)
                            Add(c, Dot(f, wb), Math.Sign(Dot(Far(a, node), wb)), 0, $"barra {a.Id}", true);
            }

            // Terças sobre a mesa de cima (perpendiculares à barra e à alma).
            if (Math.Abs(wb[2]) > 0.5)
            {
                foreach (var a in others.Where(a => Role(model, a) == MemberRole.Purlin && Math.Abs(Dot(Axis(a), xb)) < 0.1 && Math.Abs(Dot(Axis(a), wb)) < 0.1))
                    foreach (var c in ultimate)
                        if (Action(a, node, forces, c) is { } f)
                            Add(c, Dot(f, wb), Math.Sign(wb[2]), 0, $"terça {a.Id}", true);
            }

            // Apoio do modelo sob a viga, sem outra barra no nó: a reação é o cortante da ponta.
            if (others.Count == 0 && model.Supports.FirstOrDefault(p => p.Node.Id == node.Id) is { } support && support.Fixes[2] && Math.Abs(wb[2]) > 0.5)
            {
                foreach (var c in ultimate)
                    if (End(forces, b.Id, c, atStart) is { } e)
                        Add(c, atStart ? e.Vz : -e.Vz, -Math.Sign(wb[2]), bearingLength, "apoio", false);
            }

            void Add(string c, double fw, int side, double bearing, string source, bool restrained)
            {
                if (Math.Abs(fw) < 1e-6)
                    return;
                // A força comprime a mesa quando empurra a barra para longe de quem a aplica.
                loads.Add(new(c, Math.Abs(fw), fw * side < 0, bearing, endDistance, x, source, restrained));
            }
        }

        foreach (var group in loads.GroupBy(l => (l.Station, l.Compression)))
            Evaluate(b, s, g, forces, group.ToList(), checks, notes, model);
        foreach (var p in panel.GroupBy(p => p.X).Select(q => q.MaxBy(p => p.V)!).Where(p => p.V > 1e-6))
        {
            var step = Nbr8800LocalForces.PanelZone(s, g, p.N, p.V);
            step.Comment = $"V_Sd = soma das forças das mesas das vigas que chegam à mesa do pilar = {p.V:0.##} kN (sem descontar o cortante do pilar).";
            checks.Add(new MemberCheck("nbr8800.local.painel", step.Title, step.Norm!, p.C, p.X, step.Verdict?.Utilization ?? 0, step) { Forces = End(forces, b.Id, p.C, p.X < 1e-9) });
        }

        // Par de forças nas duas mesas: falhando, também vira o par de enrijecedores (5.7.9), como as forças numa mesa.
        foreach (var p in pairs.GroupBy(p => p.X).Select(q => q.MaxBy(p => p.F)!))
            Evaluate(b, s, g, forces, [new(p.C, p.F, true, 0, p.EndDistance, p.X, "vigas dos dois lados", false, p.Level)], checks, notes, model, pair: true);

        return (checks, notes);
    }

    /// <summary>
    /// Cargas concentradas no vão da barra (força de caso aplicada na barra, longe dos nós): a força na mesa é o salto do
    /// cortante V_z na posição da carga, em cada combinação última, com a soma de todos os casos. Toma-se que a carga se
    /// apoia na mesa (compressão: escoamento local, enrugamento e flambagem lateral da alma), com ℓ_n = 0 e sem contenção
    /// do giro da mesa carregada, a favor da segurança. Nulo quando a fonte de esforços não dá os esforços numa posição
    /// qualquer (<see cref="IDesignForces.ForcesAt"/>): aí fica a nota de que não foram verificadas.
    /// </summary>
    public static (List<MemberCheck> Checks, List<CriteriaIssue> Notes)? InSpan(StructuralModel model, Member b, ISection s, SteelGrade g, IDesignForces forces, IReadOnlyList<string> ultimate)
    {
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        var tolerance = 1e-6 * Math.Max(b.Length, 1);
        var positions = model.LoadCases.SelectMany(c => c.PointLoads).Where(l => l.Member.Id == b.Id && l.Position > tolerance && l.Position < b.Length - tolerance)
            .Select(l => l.Position).Order().Aggregate(new List<double>(), (list, x) => { if (list.Count == 0 || x - list[^1] > tolerance) list.Add(x); return list; });
        var eps = 1e-4 * Math.Max(b.Length, 1);
        foreach (var x in positions)
        {
            var loads = new List<FlangeLoad>();
            foreach (var c in ultimate)
            {
                if (forces.ForcesAt(b.Id, c, x - eps) is not { } before || forces.ForcesAt(b.Id, c, x + eps) is not { } after)
                    return null;
                var f = Math.Abs(before.Vz - after.Vz);
                if (f > 1e-6)
                    loads.Add(new(c, f, true, 0, Math.Min(x, b.Length - x), x, $"carga concentrada a {x:0.###} m do início", false));
            }

            if (loads.Count > 0)
                Evaluate(b, s, g, forces, loads, checks, notes, model);
        }

        return (checks, notes);
    }

    /// <summary>
    /// Barra vertical (pilar): as vigas I no plano da alma que chegam à mesa com momento levam às mesas do pilar o par
    /// M/(d − t_f) (uma comprime, a outra traciona); o painel da alma recebe o momento resultante das vigas dividido pelo
    /// braço (5.7.7.1, sem descontar o cortante do pilar, a favor da segurança).
    /// </summary>
    private static void Knee(StructuralModel model, Member b, Node node, bool atStart, double x, double endDistance, List<Member> others, double[] wb,
        IDesignForces forces, IReadOnlyList<string> ultimate, Func<Section, ISection?> iOf, List<FlangeLoad> loads,
        List<(string C, double V, double N, double X)> panel, List<(string C, double F, double X, double EndDistance, double Level)> pairs, List<CriteriaIssue> notes)
    {
        var beams = others.Where(a => Math.Abs(Dot(Axis(a), wb)) > 0.9 && iOf(a.Section) is not null).ToList();
        // Pilar que termina no nó com a viga alinhada dos dois lados: viga contínua apoiada no topo do pilar. Os momentos
        // ficam na viga (verificada pela reação do pilar sob ela), não nas mesas do pilar.
        if (endDistance == 0)
            beams = beams.Where(a => !beams.Any(o => o.Id != a.Id && Math.Abs(Dot(Axis(a), Axis(o))) > 0.99)).ToList();
        var checkedThere = beams.Where(a => model.Connections.OfType<GenericConnection>().Any(c => c.Node == node.Id && c.SupportingMember == b.Id && c.SupportedMember == a.Id
            && c.Face == SupportFace.ColumnFlange && c.Template is { } t && ConnectionChecked.Contains(t))).ToList();
        foreach (var a in checkedThere)
            notes.Add(new(CriteriaIssueKind.Note, "FORCAS_LOCALIZADAS_NA_LIGACAO", $"Nó {node.Id}: a alma e o painel do pilar diante da barra {a.Id} são verificados na ligação (chapa de topo com momento).", Nbr8800.Ref("5.7")));
        beams = beams.Except(checkedThere).ToList();
        if (beams.Count == 0)
            return;
        foreach (var c in ultimate)
        {
            var arrived = beams.Select(a => (Beam: a, I: iOf(a.Section)!, F: End(forces, a.Id, c, a.Start.Id == node.Id), Side: Math.Sign(Dot(Far(a, node), wb))))
                .Where(t => t.F is not null && Math.Abs(t.F.My) > 1e-6).ToList();
            if (arrived.Count == 0)
                continue;
            foreach (var t in arrived)
            {
                var f = Math.Abs(t.F!.My) / (t.I.D - t.I.Tf);
                loads.Add(new(c, f, true, t.I.Tf, endDistance, x, $"mesa comprimida da barra {t.Beam.Id}", true, (t.I.D - t.I.Tf) / 2));
                loads.Add(new(c, f, false, t.I.Tf, endDistance, x, $"mesa tracionada da barra {t.Beam.Id}", true, (t.I.D - t.I.Tf) / 2));
            }

            // Momento resultante das vigas no nó, no plano da alma do pilar.
            var net = arrived.Sum(t => t.Side * t.F!.My); // momento de fibra (traciona −z): dos dois lados com o mesmo sinal, equilibram
            var arm = arrived.Max(t => t.I.D - t.I.Tf);
            panel.Add((c, Math.Abs(net) / arm, End(forces, b.Id, c, atStart)?.N ?? 0, x));
            // Vigas dos dois lados com momento de mesmo sinal: as mesas de baixo (ou de cima) comprimem as duas mesas do pilar.
            var left = arrived.Where(t => t.Side < 0).ToList();
            var right = arrived.Where(t => t.Side > 0).ToList();
            var pair = left.SelectMany(l => right.Where(r => Math.Sign(r.F!.My) == Math.Sign(l.F!.My))
                .Select(r => Math.Min(Math.Abs(l.F!.My) / (l.I.D - l.I.Tf), Math.Abs(r.F!.My) / (r.I.D - r.I.Tf)))).DefaultIfEmpty(0).Max();
            if (pair > 0)
                pairs.Add((c, pair, x, endDistance, arm / 2));
        }
    }

    /// <summary>Verifica as forças de uma mesa numa estação e, se a alma não passa, indica o par de enrijecedores.</summary>
    private static void Evaluate(Member b, ISection s, SteelGrade g, IDesignForces forces, List<FlangeLoad> group, List<MemberCheck> checks, List<CriteriaIssue> notes, StructuralModel model, bool pair = false)
    {
        var worst = group.MaxBy(l => l.Force)!;
        var steps = new List<CalcStep>();
        var k = s.Tf + (s.D - 2 * s.Tf - s.H) / 2;
        if (pair)
        {
            steps.Add(Nbr8800LocalForces.WebCompressionBuckling(s, g, worst.EndDistance, worst.Force));
        }
        else if (worst.Compression)
        {
            steps.Add(Nbr8800LocalForces.WebYielding(s, g, worst.Bearing, worst.EndDistance, Math.Max(k, s.Tf), worst.Force));
            steps.Add(Nbr8800LocalForces.WebCrippling(s, g, worst.Bearing, worst.EndDistance, worst.Force));
            var m = At(forces, b, worst.Combination, worst.Station)?.My ?? 0;
            var below = Math.Abs(m) < 0.7 * g.Fy * s.Wx;
            if (Math.Abs(b.LocalAxes()[0, 2]) <= 0.7) // flambagem lateral da alma: viga sob força concentrada, não o pilar no joelho
                steps.Add(Nbr8800LocalForces.WebSidesway(s, g, Math.Max(UnbracedLength(model, b), 1e-3), worst.Restrained, below, worst.Force));
        }
        else
        {
            steps.Add(Nbr8800LocalForces.FlangeBending(s, g, Math.Max(worst.Bearing, s.Bf), worst.EndDistance, worst.Force));
            steps.Add(Nbr8800LocalForces.WebYielding(s, g, worst.Bearing, worst.EndDistance, Math.Max(k, s.Tf), worst.Force));
        }

        var where = worst.Station < 1e-9 ? "no início da barra" : worst.Station > b.Length - 1e-9 ? "no fim da barra" : $"a {worst.Station:0.###} m do início da barra";
        var at = At(forces, b, worst.Combination, worst.Station);
        foreach (var step in steps.Where(t => t.Verdict is not null))
            step.Comment = pair
                ? $"Par de forças de compressão nas duas mesas (vigas dos dois lados): F_Sd = {worst.Force:0.##} kN."
                : $"{(worst.Compression ? "Compressão" : "Tração")} na mesa, {where} ({worst.Source}): F_Sd = {worst.Force:0.##} kN.";
        var failed = steps.Where(t => t.Verdict is { Ok: false }).ToList();
        void Report(IEnumerable<CalcStep> list)
        {
            foreach (var step in list.Where(t => t.Verdict is not null))
                checks.Add(new MemberCheck(step.Id, step.Title, step.Norm!, worst.Combination, worst.Station, step.Verdict!.Utilization, step) { Forces = at });
        }

        if (failed.Count == 0)
        {
            Report(steps);
            return;
        }
        // 5.7.9: par de enrijecedores de altura total, b_s + t_w/2 ≥ b_f/3, t_s ≥ max(t_f/2; b_s/16), chapas comerciais.
        var width = Math.Min(Math.Ceiling((s.Bf / 3 - s.Tw / 2) / 0.005 - 1e-9) * 0.005, (s.Bf - s.Tw) / 2);
        var atEnd = worst.EndDistance < s.D;
        CalcStep? stiffener = null;
        var chosen = 0.0;
        // Par já modelado numa ligação do nó, na altura da força (nas duas mesas da viga, no joelho): vale ele, até as mesas.
        var atNode = worst.Station < 1e-9 ? b.Start : worst.Station > b.Length - 1e-9 ? b.End : null;
        var short_ = string.Join(", ", failed.Select(t => $"F_Rd = {t.Value:0.#} kN ({t.Norm!.Item})"));
        if (atNode is not null && Modeled(model, b, atNode, worst.Level) is { } there
            && Reacao.Catalogs.Materials.SteelGrades.Find(there.Steel) is { } own)
        {
            var full = (s.Bf - s.Tw) / 2;
            var step = Nbr8800LocalForces.Stiffener(s, g with { Fy = Math.Min(own.Fy, g.Fy) }, full, there.Thickness, atEnd, worst.Force);
            if (step.Verdict!.Ok)
            {
                Report(steps.Except(failed));
                step.Title = "Enrijecedor da ligação (par, altura total da alma)";
                step.Comment = $"{char.ToUpperInvariant(where[0])}{where[1..]} ({worst.Source}): par de chapas de {there.Thickness * 1000:0.#} mm já modelado na ligação. Sem ele, {short_}.";
                checks.Add(new MemberCheck("nbr8800.local.enrijecedor", step.Title, step.Norm!, worst.Combination, worst.Station, step.Verdict.Utilization, step) { Forces = at });
                return;
            }
        }

        foreach (var t in Plates.Where(t => t >= Math.Max(s.Tf / 2, width / 16) - 1e-9))
        {
            (stiffener, chosen) = (Nbr8800LocalForces.Stiffener(s, g, width, t, atEnd, worst.Force), t);
            if (stiffener.Verdict!.Ok)
                break;
        }

        if (stiffener is null || !stiffener.Verdict!.Ok)
        {
            Report(steps);
            if (stiffener is null)
                return;
        }
        else
        {
            // O par de enrijecedores leva a força (5.7.9): as verificações da alma que não passaram saem da lista e ficam na nota.
            Report(steps.Except(failed));
        }

        var dims = stiffener.Verdict!.Ok ? $"{width * 1000:0} x {chosen * 1000:0.#} mm" : "além das chapas comerciais (até 50 mm)";
        stiffener.Title = "Enrijecedor necessário (par, altura total da alma)";
        stiffener.Comment = $"{char.ToUpperInvariant(where[0])}{where[1..]} ({worst.Source}): par de chapas {dims}, uma de cada lado da alma, soldadas às mesas e à alma.";
        checks.Add(new MemberCheck("nbr8800.local.enrijecedor", stiffener.Title, stiffener.Norm!, worst.Combination, worst.Station, stiffener.Verdict!.Utilization, stiffener) { Forces = at });
        notes.Add(new(CriteriaIssueKind.Note, "ENRIJECEDOR_NECESSARIO", $"Enrijecedores {dims} (par) {where}: {worst.Source}, F_Sd = {worst.Force:0.#} kN > {short_}.", Nbr8800.Ref("5.7.9")));
    }

    /// <summary>
    /// Enrijecedor mais fino dos pares modelados nas ligações do nó, quando há um em cada altura ±<paramref name="level"/>
    /// (tolerância de 30 mm: chapa de mesa e chapa de topo ficam um pouco fora do meio da mesa). A posição é medida da ponta
    /// da barra, prolongada no topo do pilar; a barra alinhada do outro lado do nó conta com o sinal trocado (formato 30).
    /// </summary>
    private static StiffenerOperation? Modeled(StructuralModel model, Member b, Node node, double level)
    {
        var into = Unit(Far(b, node));
        var found = new List<(double At, StiffenerOperation Op)>();
        foreach (var c in model.Connections.OfType<GenericConnection>().Where(c => c.Node == node.Id))
            foreach (var op in c.Operations.OfType<StiffenerOperation>().Where(o => o.Enabled && o.BothSides))
                if (model.Members.FirstOrDefault(m => m.Id == op.Member) is { } m && Dot(Unit(Far(m, node)), into) is var along && Math.Abs(along) > 0.99)
                    found.Add((Math.Sign(along) * (op.Position - c.Operations.OfType<ExtendOperation>().Where(e => e.Enabled && e.Member == m.Id).Sum(e => e.Distance)), op));
        var needed = new[] { level, -level }.Select(l => found.Where(f => Math.Abs(f.At - l) <= 0.030).Select(f => f.Op).MaxBy(o => o.Thickness)).OfType<StiffenerOperation>().ToList();
        return needed.Count < 2 ? null : needed.MinBy(o => o.Thickness);
    }

    private static double[] Unit(double[] v)
    {
        var n = Math.Sqrt(Dot(v, v));
        return [v[0] / n, v[1] / n, v[2] / n];
    }

    private static MemberRole Role(StructuralModel model, Member a) => model.EffectiveDesign(a).Role;

    /// <summary>Maior trecho destravado das mesas (ℓ de 5.7.5): o L_b informado, senão o comprimento da barra.</summary>
    private static double UnbracedLength(StructuralModel model, Member b)
    {
        var lt = model.EffectiveDesign(b).LateralBuckling;
        return new[] { lt?.Top, lt?.Bottom }.Where(f => f is not null && (f.UnbracedLength is not null || f.BracePositions is { Count: > 0 }))
            .Select(f => f!.Segments(b.Length).Max()).DefaultIfEmpty(b.Length).Max();
    }

    private static double[] Axis(Member a, int row = 0)
    {
        var l = a.LocalAxes();
        return [l[row, 0], l[row, 1], l[row, 2]];
    }

    private static double[] Far(Member a, Node node)
    {
        var o = a.Start.Id == node.Id ? a.End : a.Start;
        return [o.X - node.X, o.Y - node.Y, o.Z - node.Z];
    }

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    /// <summary>Esforços na estação: nas pontas, os das seções extremas; no vão, os da posição (ou os do fim, sem ela).</summary>
    private static SectionForces? At(IDesignForces forces, Member b, string c, double x) =>
        x < 1e-9 ? End(forces, b.Id, c, true) : x > b.Length - 1e-9 ? End(forces, b.Id, c, false) : forces.ForcesAt(b.Id, c, x) ?? End(forces, b.Id, c, false);

    private static SectionForces? End(IDesignForces forces, int member, string c, bool atStart)
    {
        var st = forces.Stations(member, c);
        return st.Count == 0 ? null : atStart ? st[0] : st[^1];
    }

    /// <summary>
    /// Força que a barra <paramref name="a"/> aplica ao nó, em eixos globais, pelos esforços internos de convencoes.md
    /// (V = resultante à esquerda da seção, N positivo na tração): na ponta inicial (N, −V_y, −V_z), na final (−N, V_y, V_z).
    /// </summary>
    private static double[]? Action(Member a, Node node, IDesignForces forces, string c)
    {
        var atStart = a.Start.Id == node.Id;
        if (End(forces, a.Id, c, atStart) is not { } f)
            return null;
        var l = a.LocalAxes();
        var sign = atStart ? 1.0 : -1.0;
        return Enumerable.Range(0, 3).Select(i => sign * (f.N * l[0, i] - f.Vy * l[1, i] - f.Vz * l[2, i])).ToArray();
    }

}
