using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Grupo de chumbadores tracionados numa combinação: espaçamentos s₁ e s₂ entre os de fora (m), maior distância
/// de um deles ao eixo do pilar (m), tração total (kN), excentricidade da tração em relação ao centro do grupo (m) e
/// quantos há em cada linha de extensão s₂.</summary>
internal readonly record struct TensionGroup(double S1, double S2, double Reach, double Tension, double Eccentricity = 0, int PerRow = 2)
{
    /// <summary>Distância da linha tracionada ao eixo do pilar (m).</summary>
    public double Arm => Math.Sqrt(Math.Max(Reach * Reach - S2 * S2 / 4, 0));

    /// <summary>Tração na linha mais solicitada (kN): com duas linhas a ±Arm, T/2·(1 + e/Arm).</summary>
    public double RowTension => S1 > 0 ? Tension / 2 * (1 + Math.Min(Eccentricity / Arm, 1)) : Tension;
}

/// <summary>
/// Arrancamento do cone de concreto dos chumbadores (ACI 318-19, 17.6.2), quando a fundação do apoio está no modelo.
/// A NBR 6118 e a NBR 8800 não tratam o cone; o ACI é a referência usual. Sem fundação no nó, a base sai com a
/// pendência (<see cref="ConnectionChecks.ConePending"/>).
/// </summary>
internal static class AnchorBreakout
{
    /// <summary>φ do arrancamento do concreto: chumbador concretado no lugar, sem armadura suplementar (17.5.3, condição B).</summary>
    public const double Phi = 0.70;

    /// <summary>Folga entre a ponta do chumbador e o fundo da fundação, além do cobrimento (m).</summary>
    // shortcut: o arquivo não grava o comprimento do chumbador; h_ef = H − cobrimento − 5 cm (até a malha de baixo), dito na trilha. Ler o comprimento quando o formato tiver o campo.
    public const double BottomGap = 0.05;

    /// <summary>A fundação em que o pilar do nó nasce, ou nula.</summary>
    public static Foundation? Under(StructuralModel model, int node) =>
        model.Foundations.FirstOrDefault(f => f.Columns.Any(c => c.Node == node));

    /// <summary>
    /// Distâncias do eixo do pilar às bordas do topo da fundação, nos eixos a e b dela (m), ou nulo sem fundação. Centro =
    /// primeiro pilar + Offset (em X e Y globais), eixo a girado de Rotation; na sapata piramidal, o topo plano (pilar mais
    /// TopMargin, nulo = 2,5 cm, de cada lado). Com <paramref name="depth"/> (m abaixo do topo da sapata ou bloco), as
    /// faces do concreto nessa profundidade, sem o pilarete: é onde fica a cabeça do chumbador.
    /// </summary>
    public static (double A, double B)? Edges(StructuralModel model, int node, double? depth = null)
    {
        var f = Under(model, node);
        var at = model.Nodes.FirstOrDefault(n => n.Id == node);
        var first = f is null ? null : model.Nodes.FirstOrDefault(n => n.Id == f.Columns[0].Node);
        if (f is null || at is null || first is null)
        {
            return null;
        }

        var (dx, dy) = (at.X - first.X - f.OffsetX, at.Y - first.Y - f.OffsetY);
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var (da, db) = (Math.Abs(dx * cos + dy * sin), Math.Abs(-dx * sin + dy * cos));
        var column = f.Columns.First(c => c.Node == node);
        var margin = f.TopMargin ?? 0.025;
        if (depth is { } z)
        {
            var share = f.IsSloped ? Math.Clamp(z / (f.H - f.EdgeHeight!.Value), 0, 1) : 1;
            double At(double top, double full) => top + (full - top) * share;
            return (At(column.Ap / 2 + margin, f.A / 2 - da), At(column.Bp / 2 + margin, f.B / 2 - db));
        }

        return f.Pedestal(model).Height > 0 ? (column.Ap / 2, column.Bp / 2)
            : f.EdgeHeight is null ? (f.A / 2 - da, f.B / 2 - db) : (column.Ap / 2 + margin, column.Bp / 2 + margin);
    }

    /// <summary>Aço da armadura de suspensão do pilarete (CA-50, MPa → kN/m²) e o φ do ACI 318-19, 17.5.3(a).</summary>
    public const double TieFy = 500_000, TiePhi = 0.75;

    /// <summary>
    /// A₂/A₁ de 6.6.5 para uma placa ℓ_x × ℓ_y centrada no pilar: a maior área homotética que cabe no topo da fundação,
    /// sem saber o giro da placa em relação à fundação (o maior lado contra a menor distância), até 4. Nulo sem fundação.
    /// </summary>
    public static double? AreaRatio(StructuralModel model, int node, double lx, double ly) =>
        Edges(model, node) is var (ha, hb) ? Math.Clamp(Math.Pow(Math.Min(ha, hb) / (Math.Max(lx, ly) / 2), 2), 1, 4) : null;

    /// <summary>
    /// O passo do cone no pior dos grupos, ou a pendência quando não há fundação no nó. <paramref name="perAnchor"/> é a
    /// maior tração num chumbador (só para a pendência).
    /// </summary>
    public static CalcStep Step(StructuralModel model, int node, double perAnchor, IEnumerable<TensionGroup> groups, Member? column = null)
    {
        if (Under(model, node) is not { } f || Edges(model, node) is not var (ha, hb))
        {
            return ConnectionChecks.ConePending(perAnchor);
        }

        // Com pilarete (Foundation.Pedestal), a placa assenta nele: bordas nas faces dele, e o chumbador desce pela altura dele.
        var hp = f.Pedestal(model).Height;
        var hef = f.H - f.Cover - BottomGap + hp;
        var worst = groups.Select(g => (g, r: Resistance(f.Fck, hef, RowEdges(model, node, g, column) is var (arm, line) ? Math.Min(arm, line) : 0, g)))
            .MaxBy(x => x.g.Tension / Math.Max(x.r.Rd, 1e-9));
        if (worst.g.Tension <= 0 || hef <= 0)
        {
            return ConnectionChecks.ConePending(perAnchor);
        }

        var (g, r) = worst;
        if (hp > 0 && g.Tension > Phi * r.Rd)
        {
            return Suspension(model, f, hp, hef, g.Tension, Phi * r.Rd, 2 * ha, 2 * hb);
        }

        return new CalcStep
        {
            Id = "ligacao.chumbador.cone",
            Title = "Arrancamento do cone de concreto dos chumbadores",
            Formula = "φ·N_cbg = φ·(A_Nc/A_Nco)·ψ_ec,N·ψ_ed,N·ψ_c,N·N_b; N_b = k_c·√f'_c·h_ef^1,5",
            Symbols =
            [
                new TrailSymbol("N_Sd", g.Tension, "kN", "tração no grupo de chumbadores"),
                new TrailSymbol("h_ef", r.Hef, "m", $"profundidade adotada (fundação {f.Id}: H − cobrimento − {BottomGap:0.00} m)"),
                new TrailSymbol("c_a,mín", r.Edge, "m", "menor distância de um chumbador à borda da fundação"),
                new TrailSymbol("A_Nc/A_Nco", r.AreaRatio, "", "área projetada do grupo"),
                new TrailSymbol("ψ_ec,N", r.Ecc, "", "excentricidade da tração"),
                new TrailSymbol("ψ_ed,N", r.Edged, "", "borda"),
                new TrailSymbol("N_b", r.Nb, "kN", "k_c = 10, concreto fissurado (ψ_c,N = 1,0)"),
            ],
            Value = Phi * r.Rd,
            Unit = "kN",
            Norm = new NormReference("ACI 318", "2019", "17.6.2"),
            Comment = $"O chumbador precisa chegar a h_ef = {r.Hef:0.000} m abaixo do topo da fundação, com cabeça ou porca e arruela.",
            Verdict = new TrailVerdict(g.Tension <= Phi * r.Rd + 1e-9, r.Rd > 1e-9 ? g.Tension / (Phi * r.Rd) : 99),
        };
    }

    /// <summary>
    /// 17.5.2.1(a): sem o cone, as barras verticais do pilarete junto aos chumbadores levam a tração inteira, A_s = N/(φ·f_y),
    /// se ancoram dos dois lados do cone. A barra mais afastada que conta fica a 0,5·h_ef do chumbador e cruza o cone
    /// (1,5 : 1) a 2/3·h_ef do topo: acima, ℓ_b,nec reta até o topo menos o cobrimento; abaixo, ℓ_b,nec com gancho até o
    /// pé da barra, na malha da sapata (NBR 6118:2023, 9.4.2.5). Daí sai a faixa de h_ef do chumbador. Barras do pilarete
    /// pela mínima; conta só a face com menos barras.
    /// shortcut: com momento ou tração grandes a verificação PILARETE pode adotar mais barras, e esta conta não as vê; ler as adotadas quando o arranjo maior passar a ser comum.
    /// </summary>
    internal static CalcStep Suspension(StructuralModel model, Foundation f, double hp, double hef, double tension, double cone, double ap, double bp)
    {
        var bars = FoundationDesigner.PedestalBars(ap, bp, f.Cover, f.Fck, hp, []).Bars;
        var phi = bars.Diameter;
        var face = 2 + Math.Min(bars.AlongA, bars.AlongB);
        var provided = face * Math.PI * phi * phi / 4;
        var steel = tension / (TiePhi * TieFy);
        var mesh = (f.Bars ?? []).Where(b => b.Position is "a" or "b").Sum(b => b.Diameter);
        var foot = hp + f.H - f.Cover - mesh - phi / 2;
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        var ratio = Math.Min(steel, provided);
        var (top, bottom) = (Anchorage.Necessary(phi, concrete, ratio, provided), Anchorage.Necessary(phi, concrete, ratio, provided, AnchorageEnd.Hook));
        var (lo, hi) = (1.5 * (top + f.Cover), 1.5 * (foot - bottom));
        var depth = Math.Clamp(hef, lo, Math.Max(lo, hi));
        var ok = steel <= provided + 1e-12 && lo <= hi + 1e-9;
        return new CalcStep
        {
            Id = "ligacao.chumbador.cone",
            Title = "Armadura de suspensão no pilarete (o cone de concreto sozinho não basta)",
            Formula = "A_s = N_Sd/(φ·f_y) ≤ A_s,face; 1,5·(ℓ_b,nec + c) ≤ h_ef ≤ 1,5·(z_pé − ℓ_b,nec,gancho)",
            Symbols =
            [
                new TrailSymbol("N_Sd", tension, "kN", "tração no grupo de chumbadores"),
                new TrailSymbol("φ·N_cbg", cone, "kN", $"cone sem armadura, bordas do pilarete {ap:0.00} × {bp:0.00} m"),
                new TrailSymbol("A_s", steel * 1e4, "cm²", "φ = 0,75, CA-50"),
                new TrailSymbol("A_s,face", provided * 1e4, "cm²", $"{face} φ{phi * 1000:0.#} na face com menos barras"),
                new TrailSymbol("ℓ_b,nec", top, "m", "acima do cone, reta"),
                new TrailSymbol("ℓ_b,nec,gancho", bottom, "m", "abaixo do cone, com gancho"),
                new TrailSymbol("z_pé", foot, "m", "do topo do pilarete ao pé da barra, na malha da sapata"),
            ],
            Value = steel * 1e4,
            Unit = "cm²",
            Norm = new NormReference("ACI 318", "2019", "17.5.2.1"),
            Comment = ok
                ? $"Chumbador com h_ef entre {lo:0.00} e {hi:0.00} m (adotado {depth:0.00} m): as barras do pilarete ancoram dos dois lados do cone."
                : steel > provided ? "As barras da face do pilarete não bastam: aumente a bitola ou o pilarete."
                : "Não há h_ef em que as barras ancorem dos dois lados do cone: aumente a altura da sapata ou use gancho em cima.",
            Verdict = new TrailVerdict(ok, Math.Max(steel / provided, lo > hi ? lo / hi : 0)),
        };
    }

    /// <summary>
    /// Distâncias de borda das linhas de chumbadores: <c>Arm</c> à face paralela às linhas de extensão s₂, <c>Line</c> à outra.
    /// Com o pilar alinhado à fundação e o braço conhecido (<paramref name="column"/>, base de perfil I), cada uma na sua face;
    /// alinhado sem o braço, a menor face contra o maior afastamento; girado, contra o círculo dos chumbadores.
    /// </summary>
    internal static (double Arm, double Line) RowEdges(StructuralModel model, int node, TensionGroup g, Member? column, double? depth = null)
    {
        var (ha, hb) = Edges(model, node, depth)!.Value;
        var known = column is not null;
        column ??= model.Members.FirstOrDefault(m => (m.Start.Id == node || m.End.Id == node) && Math.Abs(m.LocalAxes()[0, 2]) > 0.999);
        return ArmAlongA(model, node, column) switch
        {
            null => (Math.Min(ha, hb) - g.Reach, Math.Min(ha, hb) - g.Reach),
            _ when !known => (Math.Min(ha, hb) - Math.Max(g.Arm, g.S2 / 2), Math.Min(ha, hb) - Math.Max(g.Arm, g.S2 / 2)),
            true => (ha - g.Arm, hb - g.S2 / 2),
            false => (hb - g.Arm, ha - g.S2 / 2),
        };
    }

    /// <summary>A altura da seção do pilar fica no eixo a da fundação (verdadeiro), no b (falso) ou girada (nulo).</summary>
    internal static bool? ArmAlongA(StructuralModel model, int node, Member? column)
    {
        if (column is null || Under(model, node) is not { } f)
        {
            return null;
        }

        var row = column.Section.AxisOnLocalY == SectionAxis.Y ? 1 : 2;
        var axes = column.LocalAxes();
        var along = Math.Abs(axes[row, 0] * Math.Cos(f.Rotation) + axes[row, 1] * Math.Sin(f.Rotation));
        return along > 0.999 ? true : along < 0.045 && Math.Abs(axes[0, 2]) > 0.999 ? false : null;
    }

    /// <summary>
    /// Cabeça do chumbador, que o cone (ou a armadura de suspensão no lugar dele) não cobre: a área de apoio A_brg que o
    /// arrancamento (17.6.3.2.2, N_p = 8·A_brg·f'_c, fissurado) e o rompimento lateral pedem (17.6.4, com h_ef &gt; 2,5·c_a1:
    /// N_sb = 13·c_a1·√A_brg·√f'_c em N e mm; canto, (1 + c_a2/c_a1)/4; linha com s &lt; 6·c_a1, 1 + s/(6·c_a1)). O arquivo não
    /// guarda a cabeça: basta a porca sextavada pesada ou sai a chapa quadrada, que precisa caber no cobrimento (17.9.2) e entre
    /// os chumbadores. Bordas na profundidade da cabeça, que passa do pilarete e fica dentro da sapata ou do bloco.
    /// </summary>
    public static CalcStep? Head(StructuralModel model, int node, double diameter, IEnumerable<TensionGroup> groups, Member? column = null)
    {
        if (Under(model, node) is not { } f || Edges(model, node) is null)
        {
            return null;
        }

        var hef = f.H - f.Cover - BottomGap + f.Pedestal(model).Height;
        var fc = f.Fck / 1000;
        var d = diameter * 1000;
        var nut = 1.5 * d + 3; // porca sextavada pesada, entre faces (mm)
        var shank = Math.PI * d * d / 4;
        var nutArea = Math.Sqrt(3) / 2 * nut * nut - shank;
        var worst = groups.Where(g => g.Tension > 1e-6).Select(g =>
        {
            var (arm, line) = RowEdges(model, node, g, column, hef - f.Pedestal(model).Height);
            var pull = g.RowTension / g.PerRow;
            var gap = g.PerRow > 1 ? g.S2 / (g.PerRow - 1) : 0;
            var area = pull * 1000 / (Phi * 8 * fc);
            // Linha mais tracionada contra a face paralela a ela; e os chumbadores da ponta (um por linha) contra a outra face.
            var lateral = Math.Max(Blowout(g.RowTension, g.PerRow, gap, g.S2, arm, line), Blowout(g.Tension / g.PerRow, g.S1 > 0 ? 2 : 1, g.S1, g.S1, line, arm));
            var edge = Math.Min(arm, line);
            var needed = Math.Max(area, lateral);
            var side = needed <= nutArea ? nut : Math.Ceiling(Math.Sqrt(needed + shank) / 5) * 5;
            var room = Math.Min(2 * (edge - f.Cover), Math.Min(gap > 0 ? gap : double.MaxValue, g.S1 > 0 ? g.S1 : double.MaxValue)) * 1000;
            return (g, pull, area, lateral, edge, side, room, use: room > 0 ? Math.Min(side / room, 99) : 99);
        }).DefaultIfEmpty().MaxBy(x => (x.use, Math.Max(x.area, x.lateral)));
        if (worst.g.Tension <= 0)
        {
            return null;
        }

        var ok = worst.use <= 1 + 1e-9;
        var plate = worst.side > nut;
        return new CalcStep
        {
            Id = "ligacao.chumbador.cabeca",
            Title = "Cabeça dos chumbadores: arrancamento e rompimento lateral do concreto",
            Formula = "A_brg ≥ N/(φ·8·f'_c); com h_ef > 2,5·c_a1, N ≤ φ·13·c_a1·√A_brg·√f'_c·(1 + s/(6·c_a1))",
            Symbols =
            [
                new TrailSymbol("N_ua,i", worst.pull, "kN", "tração num chumbador"),
                new TrailSymbol("c_a,mín", worst.edge, "m", "do chumbador à face mais próxima, na profundidade da cabeça"),
                new TrailSymbol("h_ef", hef, "m", "profundidade disponível"),
                new TrailSymbol("A_brg,17.6.3", worst.area / 100, "cm²", "pelo arrancamento"),
                new TrailSymbol("A_brg,17.6.4", double.IsFinite(worst.lateral) ? worst.lateral / 100 : 9999, "cm²", "pelo rompimento lateral (zero se h_ef ≤ 2,5·c_a1)"),
                new TrailSymbol("A_brg,porca", nutArea / 100, "cm²", $"porca sextavada pesada, {nut:0} mm entre faces"),
                new TrailSymbol("ℓ_máx", Math.Max(worst.room, 0) / 1000, "m", "maior cabeça que cabe no cobrimento e entre chumbadores"),
            ],
            Value = double.IsFinite(worst.side) ? worst.side / 1000 : 9.999,
            Unit = "m",
            Norm = new NormReference("ACI 318", "2019", "17.6.3 e 17.6.4"),
            Comment = !ok ? "A cabeça necessária não cabe no concreto: afaste os chumbadores da borda (pilarete maior) ou use mais chumbadores."
                : plate ? $"Na ponta do chumbador, chapa quadrada de {worst.side:0} mm com pelo menos {Math.Ceiling((worst.side - nut) / 2):0} mm de espessura, presa por porca."
                : "Porca sextavada pesada na ponta do chumbador basta.",
            Verdict = new TrailVerdict(ok, worst.use),
        };

        // Área de apoio (mm²) que o rompimento lateral de n chumbadores com a tração total pede numa face; zero quando não se aplica.
        double Blowout(double tension, int count, double pitch, double span, double ca1, double ca2)
        {
            if (ca1 <= 0)
            {
                return double.PositiveInfinity;
            }

            if (hef <= 2.5 * ca1)
            {
                return 0;
            }

            var factor = count > 1 && pitch < 6 * ca1 ? 1 + span / (6 * ca1) : count * (1 + Math.Clamp(ca2 / ca1, 1, 3)) / 4;
            return Math.Pow(tension * 1000 / (Phi * 13 * ca1 * 1000 * Math.Sqrt(fc) * factor), 2);
        }
    }

    /// <summary>
    /// Posição dos chumbadores (ACI 318-19, 17.9.2(a), concretados no lugar e sem torque): 4·d_a entre eixos e, com a fundação no
    /// modelo, o cobrimento dela entre o chumbador e a face do topo. Vale também sem tração nem cortante.
    /// </summary>
    public static CalcStep Layout(StructuralModel model, int node, double diameter, TensionGroup g, Member? column = null)
    {
        var s = Math.Min(g.PerRow > 1 ? g.S2 / (g.PerRow - 1) : double.MaxValue, g.S1 > 0 ? g.S1 : double.MaxValue);
        var step = new CalcStep
        {
            Id = "ligacao.chumbador.posicao",
            Title = "Espaçamento e borda mínimos dos chumbadores",
            Formula = "s ≥ 4·d_a; c_a ≥ c + d_a/2",
            Symbols =
            [
                new TrailSymbol("d_a", diameter, "m", "chumbador"),
                new TrailSymbol("s", s, "m", "menor distância entre eixos"),
            ],
            Value = 4 * diameter,
            Unit = "m",
            Norm = new NormReference("ACI 318", "2019", "17.9.2"),
            Comment = s < 4 * diameter - 1e-9 ? "Afaste os chumbadores entre si ou use menos chumbadores." : null,
        };
        var use = 4 * diameter / s;
        if (Under(model, node) is { } f && Edges(model, node) is not null)
        {
            var (arm, line) = RowEdges(model, node, g, column);
            var (edge, needed) = (Math.Min(arm, line), f.Cover + diameter / 2);
            step.Symbols = [.. step.Symbols, new TrailSymbol("c_a", edge, "m", $"do eixo do chumbador à face do topo (fundação {f.Id})"), new TrailSymbol("c", f.Cover, "m", "cobrimento")];
            use = Math.Max(use, edge > 0 ? Math.Min(needed / edge, 99) : 99);
            if (edge < needed - 1e-9)
            {
                step.Comment = $"O chumbador fica a {edge * 1000:0} mm da face do concreto, e o cobrimento pede {needed * 1000:0} mm: aumente o pilarete ou o topo da fundação, ou aproxime os chumbadores do pilar.";
            }
        }

        // Medida atendida não é aproveitamento: com a razão dela, a base leve esconderia o esforço que a governa.
        step.Verdict = new TrailVerdict(use <= 1 + 1e-9, use <= 1 + 1e-9 ? 0 : use);
        return step;
    }

    /// <summary>φ do dente de cisalhamento, contato e quebra da borda (17.11.1.1).</summary>
    public const double LugPhi = 0.65;

    /// <summary>
    /// Quebra da borda do concreto na frente do dente de cisalhamento (17.11.3), que a pressão de contato não cobre:
    /// V_cb = (A_Vc/A_Vco)·ψ_ed·ψ_h·V_b, com V_b = 3,7·√f'_c·c_a1^1,5 (17.7.2.2.1b, N e mm) e A_Vc sem a área do dente. O dente
    /// fica centrado no pilar, normal ao y local; cada cortante contra a face para onde empurra. Se o concreto não basta e
    /// há pilarete, sai a pendência com os estribos do topo que levam a cortante inteira (17.5.2.1(b)).
    /// </summary>
    public static CalcStep? LugEdge(StructuralModel model, int node, Member column, ShearLug lug, IReadOnlyList<(double Vy, double Vz)> shears)
    {
        if (Under(model, node) is not { } f || Edges(model, node) is not var (ha, hb) || shears.Count == 0)
        {
            return null;
        }

        // hz: semilado na direção z do pilar; girado, a menor distância nas duas.
        var alongA = LocalZAlongA(model, node, column);
        var (hy, hz) = alongA is null ? (Math.Min(ha, hb), Math.Min(ha, hb)) : alongA.Value ? (hb, ha) : (ha, hb);
        var hp = f.Pedestal(model).Height;
        var depth = lug.Depth - ColumnBaseDesign.Grout;
        // Paralela a uma face lateral, a mesma quebra vale o dobro, com ψ_ed = 1 (17.7.2.1(c)).
        var (y, z) = (Breakout(hy - lug.Thickness / 2, lug.Width, hz), Breakout(hz - lug.Width / 2, lug.Thickness, hy));
        var worst = shears.SelectMany(v => new[] { (V: v.Vy, R: y), (V: v.Vz, R: z), (V: v.Vy, R: Along(z)), (V: v.Vz, R: Along(y)) })
            .MaxBy(x => x.V / Math.Max(LugPhi * x.R.Vcb, 1e-9));
        if (worst.V <= 1e-6)
        {
            return null;
        }

        var (v, r) = worst;
        var rd = LugPhi * r.Vcb;
        var ties = v > rd && hp > 0 ? TopTies(v, r.Ca1, depth + 0.5 * r.Ca1, f.Cover) : null;
        var held = ties is not null;
        return new CalcStep
        {
            Id = held ? ConnectionChecks.PendingPrefix + ".dente.estribos" : "ligacao.dente.concreto",
            Title = held ? $"Pendência: {ties} estribos φ6,3 no topo do pilarete para a cortante do dente" : "Quebra da borda do concreto na frente do dente de cisalhamento",
            Formula = "φ·V_cb = φ·(A_Vc/A_Vco)·ψ_ed,V·ψ_h,V·V_b; V_b = 3,7·√f'_c·c_a1^1,5",
            Symbols =
            [
                new TrailSymbol("V_Sd", v, "kN", "cortante no dente"),
                new TrailSymbol("c_a1", r.Ca1, "m", "do dente à face que quebra"),
                new TrailSymbol("A_Vc/A_Vco", r.Ratio, "", "área projetada, sem a do dente"),
                new TrailSymbol("ψ_ed,V", r.Edged, "", "bordas laterais"),
                new TrailSymbol("ψ_h,V", r.Thin, "", "altura do concreto"),
                new TrailSymbol("V_b", r.Vb, "kN", "concreto fissurado"),
            ],
            Value = rd,
            Unit = "kN",
            Norm = new NormReference("ACI 318", "2019", "17.11.3"),
            Comment = held
                ? $"O concreto sozinho não leva a cortante: ponha {ties} estribos fechados φ6,3 (CA-50) a cada 5 cm a partir do topo do pilarete, em volta das barras verticais (17.5.2.1(b)). O pacote de barras não os desenha."
                : v > rd ? "Aumente a distância do dente à borda ou arme o topo do concreto para a cortante." : null,
            Verdict = held ? null : new TrailVerdict(v <= rd + 1e-9, v / Math.Max(rd, 1e-9)),
        };

        static (double Vcb, double Ca1, double Ratio, double Edged, double Thin, double Vb) Along((double Vcb, double Ca1, double Ratio, double Edged, double Thin, double Vb) r) =>
            r.Edged > 0 ? r with { Vcb = 2 * r.Vcb / r.Edged, Edged = 1 } : r;

        (double Vcb, double Ca1, double Ratio, double Edged, double Thin, double Vb) Breakout(double ca1, double width, double side)
        {
            if (ca1 <= 0)
            {
                return (0, Math.Max(ca1, 0), 0, 0, 0, 0);
            }

            var high = f.H + hp;
            var area = Math.Min(width + 3 * ca1, 2 * side) * Math.Min(depth + 1.5 * ca1, high) - width * depth;
            var ratio = area / (4.5 * ca1 * ca1);
            var edged = Math.Min(1, 0.7 + 0.3 * Math.Max(side - width / 2, 0) / (1.5 * ca1));
            var thin = Math.Max(1, Math.Sqrt((depth + 1.5 * ca1) / high));
            var vb = 3.7 * Math.Sqrt(f.Fck / 1000) * Math.Pow(ca1 * 1000, 1.5) / 1000;
            return (ratio * edged * thin * vb, ca1, ratio, edged, thin, vb);
        }
    }

    /// <summary>
    /// Estribos fechados φ6,3 (CA-50, dois ramos) no topo do pilarete que levam a cortante inteira no lugar do concreto
    /// (17.5.2.1(b)): a cada 5 cm no trecho <paramref name="reach"/> (0,5·c_a1, mais a altura do dente). Nulo se não cabem.
    /// </summary>
    private static int? TopTies(double shear, double ca1, double reach, double cover)
    {
        const double tie = 0.0063;
        var ties = (int)Math.Ceiling(shear / (TiePhi * TieFy * 2 * Math.PI * tie * tie / 4) - 1e-9);
        return ca1 > cover + tie && ties <= Math.Floor(reach / 0.05 + 1e-9) ? ties : null;
    }

    /// <summary>
    /// Quebra da borda pelos quatro chumbadores que levam a cortante (bases de tubo, de cantoneira e pé de escada; 17.7.2),
    /// contra a face mais próxima, porque a resultante pode ir para qualquer lado: a linha da frente leva metade, ou tudo
    /// quando s₁ &lt; c_a1, e a de trás, tudo (casos 1 a 3 da Figura R17.7.2.1b). Com a tração do grupo
    /// (<paramref name="pull"/>, aproveitamento), a soma de 17.8.3, até 1,2. O arrancamento por trás (17.7.3) não governa
    /// chumbador comprido: vale o dobro do cone, que perto da borda já passa da quebra dela.
    /// </summary>
    public static CalcStep? AnchorShear(StructuralModel model, int node, double diameter, TensionGroup g, double shear, double pull)
    {
        if (Under(model, node) is not { } f || Edges(model, node) is not var (ha, hb) || shear <= 1e-6)
        {
            return null;
        }

        var hp = f.Pedestal(model).Height;
        var (high, d) = (f.H + hp, diameter * 1000);
        var near = RowEdges(model, node, g, null).Arm;
        var (s, w) = (Math.Min(g.S1, g.S2), Math.Max(g.S1, g.S2));
        var front = Breakout(near);
        var back = Breakout(near + s);
        var (v, r) = near > s || shear / 2 / Math.Max(front.Vcb, 1e-9) >= shear / Math.Max(back.Vcb, 1e-9)
            ? (near > s ? shear : shear / 2, front) : (shear, back);
        var rd = Phi * r.Vcb;
        var alone = v / Math.Max(rd, 1e-9);
        var together = pull > 0.2 && alone > 0.2 ? (pull + alone) / 1.2 : 0;
        var ties = Math.Max(alone, together) > 1 && hp > 0 ? TopTies(shear, r.Ca1, 0.5 * r.Ca1, f.Cover) : null;
        return new CalcStep
        {
            Id = ties is not null ? ConnectionChecks.PendingPrefix + ".chumbador.estribos" : "ligacao.chumbador.borda",
            Title = ties is not null ? $"Pendência: {ties} estribos φ6,3 no topo do pilarete para a cortante dos chumbadores" : "Quebra da borda do concreto pela cortante dos chumbadores",
            Formula = "φ·V_cbg = φ·(A_Vc/A_Vco)·ψ_ed,V·ψ_h,V·V_b; N/(φ·N_n) + V/(φ·V_n) ≤ 1,2",
            Symbols =
            [
                new TrailSymbol("V_Sd", v, "kN", "cortante na linha que quebra"),
                new TrailSymbol("c_a1", r.Ca1, "m", "da linha à face mais próxima"),
                new TrailSymbol("A_Vc/A_Vco", r.Ratio, "", "área projetada"),
                new TrailSymbol("ψ_ed,V", r.Edged, "", "bordas laterais"),
                new TrailSymbol("ψ_h,V", r.Thin, "", "altura do concreto"),
                new TrailSymbol("V_b", r.Vb, "kN", "concreto fissurado"),
                new TrailSymbol("N/(φ·N_n)", pull, "", "tração no concreto"),
            ],
            Value = rd,
            Unit = "kN",
            Norm = new NormReference("ACI 318", "2019", "17.7.2 e 17.8.3"),
            Comment = ties is not null
                ? $"O concreto sozinho não leva a cortante: ponha {ties} estribos fechados φ6,3 (CA-50) a cada 5 cm a partir do topo do pilarete, em volta das barras verticais (17.5.2.1(b)). O pacote de barras não os desenha."
                : Math.Max(alone, together) > 1 ? "Afaste os chumbadores da borda (sapata, bloco ou pilarete maior) ou arme o topo do concreto para a cortante." : null,
            Verdict = ties is not null ? null : new TrailVerdict(Math.Max(alone, together) <= 1 + 1e-9, Math.Max(alone, together)),
        };

        (double Vcb, double Ca1, double Ratio, double Edged, double Thin, double Vb) Breakout(double ca1)
        {
            if (ca1 <= 0)
            {
                return (0, 0, 0, 0, 0, 0);
            }

            // Laterais: a menor face menos meio grupo dos dois lados; 17.7.2.1.2 encurta c_a1 quando as duas e a altura ficam a menos de 1,5·c_a1.
            var side = Math.Max(Math.Min(ha, hb) - w / 2, 0);
            if (side < 1.5 * ca1 && high < 1.5 * ca1)
            {
                ca1 = Math.Max(Math.Max(side, high) / 1.5, w / 3);
            }

            var c = ca1 * 1000;
            var ratio = (w + 2 * Math.Min(1.5 * ca1, side)) * Math.Min(1.5 * ca1, high) / (4.5 * ca1 * ca1);
            var edged = Math.Min(1, 0.7 + 0.3 * side / (1.5 * ca1));
            var thin = Math.Max(1, Math.Sqrt(1.5 * ca1 / high));
            // 17.7.2.2.1 (SI), com ℓ_e = 8·d, o limite do chumbador comprido.
            var vb = Math.Sqrt(f.Fck / 1000) * Math.Pow(c, 1.5) / 1000 * Math.Min(0.6 * Math.Pow(8, 0.2) * Math.Sqrt(d), 3.7);
            return (ratio * edged * thin * vb, ca1, ratio, edged, thin, vb);
        }
    }

    private static bool? LocalZAlongA(StructuralModel model, int node, Member column) =>
        ArmAlongA(model, node, column) is not { } arm ? null : column.Section.AxisOnLocalY == SectionAxis.Y ? !arm : arm;

    /// <summary>N_cbg (kN, sem φ) de um grupo pelo ACI 318-19 17.6.2, com <paramref name="edge"/> = c_a,mín (m) igual nos quatro lados, a favor da segurança.</summary>
    internal static (double Rd, double Hef, double Edge, double AreaRatio, double Ecc, double Edged, double Nb) Resistance(double fck, double hef, double edge, TensionGroup g)
    {
        edge = Math.Max(edge, 0);
        // 17.6.2.1.2: com as bordas a menos de 1,5·h_ef dos dois lados, h_ef do cálculo cai para max(c_a,máx/1,5, s/3).
        if (edge < 1.5 * hef)
        {
            hef = Math.Min(hef, Math.Max(edge / 1.5, Math.Max(g.S1, g.S2) / 3));
        }

        var reach = Math.Min(1.5 * hef, edge);
        var anc = (g.S1 + 2 * reach) * (g.S2 + 2 * reach);
        var anco = 9 * hef * hef;
        var ecc = 1 / (1 + g.Eccentricity / (1.5 * hef));
        var edged = edge >= 1.5 * hef ? 1 : 0.7 + 0.3 * edge / (1.5 * hef);
        // 17.6.2.2.1 (SI): N_b = 10·λ_a·√f'_c·h_ef^1,5 em N, f'_c em MPa e h_ef em mm; f'_c tomado como f_ck.
        var nb = 10 * Math.Sqrt(fck / 1000) * Math.Pow(hef * 1000, 1.5) / 1000;
        return (anc / anco * ecc * edged * nb, hef, edge, anc / anco, ecc, edged, nb);
    }
}
