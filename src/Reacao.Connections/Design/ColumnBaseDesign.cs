using Reacao.Codes;
using Reacao.Codes.Trail;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Base de pilar verificada na combinação que governa.</summary>
/// <param name="Combination">Combinação última de maior aproveitamento.</param>
/// <param name="Axial">N_Sd (compressão positiva).</param>
/// <param name="Moment">M_Sd no eixo de maior inércia do pilar.</param>
/// <param name="Shear">V_Sd (resultante das duas cortantes).</param>
/// <param name="Result">Resultado da NBR 8800, 6.7.</param>
public sealed record ColumnBaseCheck(string Combination, double Axial, double Moment, double Shear, ColumnBaseResult Result)
{
    /// <summary>|V_y| e |V_z| no eixo do pilar, de que <see cref="Shear"/> é a resultante (o dente leva cada uma de um jeito).</summary>
    public double Vy { get; init; }

    /// <inheritdoc cref="Vy"/>
    public double Vz { get; init; }
}

/// <summary>
/// Base de pilar montada (roteiro 8.2c, ADR 0161) sobre <see cref="Nbr8800ColumnBase"/>: as cotas do perfil I de
/// catálogo do pilar e os dados da ligação formam a base da NBR 8800 (6.7), e os esforços são os de todas as barras
/// do nó, em cada combinação (a diagonal presa no pé entra).
/// </summary>
public static class ColumnBaseDesign
{
    /// <summary>A base da NBR 8800 para a ligação, ou o motivo de não montar.</summary>
    public static (ColumnBase? Base, string? Problem) Build(StructuralModel model, ColumnBaseConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var column = model.Members.FirstOrDefault(m => m.Id == c.Column);
        if (column is null)
        {
            return (null, $"Ligação {c.Id}: pilar {c.Column} fora do modelo.");
        }

        if (ConnectionChecks.BaseShape(column) is not var (d, bf, tw, _, _))
        {
            return (null, $"Ligação {c.Id}: o pilar {column.Id} não tem perfil I de catálogo nem é de dois U em caixão.");
        }

        // Tipo 1: chumbadores fora das mesas, a a_1 da face (ℓ_x = d + 4·a_1), então a = d/2 + a_1.
        var arm = c.AnchorArm ?? (c.Type == 1 ? d / 2 + c.A1 : (double?)null);
        if (arm is null)
        {
            return (null, $"Ligação {c.Id}: na base tipo 2 informe o braço a dos chumbadores.");
        }

        // A₂/A₁ informado vale; sem ele (1), o da fundação do apoio quando ela está no modelo (6.6.5).
        var b = new ColumnBase(d, bf, tw, c.Type, c.Anchors, c.AnchorDiameter, c.A1, c.A2, arm.Value, c.PlateThickness,
            ConnectionMaterials.Steel(c.PlateSteel), ConnectionMaterials.Steel(c.AnchorSteel), c.Fck, c.ConcreteAreaRatio);
        return (c.ConcreteAreaRatio <= 1 && AnchorBreakout.AreaRatio(model, c.Node, b.Lx, b.Ly) is { } ratio ? b with { ConcreteAreaRatio = ratio } : b, null);
    }

    /// <summary>
    /// Verifica a base em todas as combinações últimas e devolve a de maior aproveitamento (as que não atendem vêm
    /// antes). N (tração positiva) vira N_Sd de compressão positiva; o momento é o do eixo de maior inércia.
    /// </summary>
    public static (ColumnBaseCheck? Check, string? Problem) Governing(StructuralModel model, IDesignForces forces, ColumnBaseConnection c) => Governing(model, forces, c, null);

    internal static (ColumnBaseCheck? Check, string? Problem) Governing(StructuralModel model, IDesignForces forces, ColumnBaseConnection c, IReadOnlyList<MemberEndForces>? ends)
    {
        var (checks, problem) = Each(model, forces, c, ends);
        // No dimensionamento, antes de a sapata existir: o concreto folgado dela (A₂/A₁ até 4) encurta a faixa comprimida e leva a resultante para
        // a borda da placa, que pede mais espessura no caso C3. A base nasce servindo aos dois extremos.
        if (forces is Reserve && c.ConcreteAreaRatio <= 1 && AnchorBreakout.AreaRatio(model, c.Node, 1, 1) is null)
        {
            var confined = new ColumnBaseConnection(c.Id, c.Node, c.Column, c.Type, c.Anchors, c.AnchorDiameter, c.A1, c.A2, c.PlateThickness, c.PlateSteel, c.AnchorSteel, c.Fck, 4)
            {
                AnchorArm = c.AnchorArm,
                ShearLug = c.ShearLug,
                WeldLeg = c.WeldLeg,
            };
            checks = [.. checks, .. Each(model, forces, confined, ends).Checks];
        }

        var governing = checks.OrderBy(x => x.Result.Ok ? 1 : 0).ThenByDescending(x => x.Result.Trail.Verdict?.Utilization ?? 0).FirstOrDefault();
        if (governing is not null && c.ShearLug is { } lug && governing.Result.Trail.Find(LugWeldId) is null)
        {
            governing.Result.Trail.Add(LugSummary(c, lug, checks));
        }

        return (governing, problem);
    }

    internal const string LugWeldId = "nbr8800.base.soldadente";

    /// <summary>
    /// O dente na trilha da combinação que governa a base, quando ela não é uma das que o usam: o memorial mostrava só o
    /// atrito, sem dizer por que há dente nem se ele atende (Testes, 26/12, galpão IBLab). Traz a pior combinação em que o
    /// atrito não basta, com as contas do dente, ou diz que nenhuma o solicita.
    /// </summary>
    private static CalcStep LugSummary(ColumnBaseConnection c, ShearLug lug, IReadOnlyList<ColumnBaseCheck> checks)
    {
        var size = $"{lug.Width * 1000:F0} × {lug.Depth * 1000:F0} × {lug.Thickness * 1000:F0} mm";
        var worst = checks.Where(x => x.Result.Trail.Find(LugWeldId) is not null)
            .Select(x => (x.Combination, Lug: LugCheck(c, lug, c.PlateThickness, x.Vy, x.Vz)))
            .OrderByDescending(x => x.Lug.Utilization).FirstOrDefault();
        var step = new CalcStep
        {
            Id = "nbr8800.base.dente",
            Title = worst.Combination is null ? $"Dente de cisalhamento {size}" : $"Dente de cisalhamento {size}, na pior combinação em que o atrito não basta ({worst.Combination})",
            Norm = Nbr8800.Ref("6.7.2.4"),
        };
        if (worst.Combination is null)
        {
            step.Comment = "O atrito (6.7.2.3) leva a cortante em todas as combinações: o dente não é solicitado.";
            return step;
        }

        foreach (var s in worst.Lug.Steps)
        {
            step.Add(s);
        }

        step.Comment = worst.Lug.Ok ? "Nessas combinações a cortante vai toda para o dente (6.7.2.4), que atende." : worst.Lug.Comment;
        step.Verdict = new TrailVerdict(worst.Lug.Ok, worst.Lug.Utilization);
        return step;
    }

    /// <summary>A base em cada combinação última, ou o motivo de não verificar (lista vazia).</summary>
    /// <param name="ends">Esforços no pé do pilar já lidos (a escada verifica centenas de bases com os mesmos); nulo lê todos.</param>
    internal static (IReadOnlyList<ColumnBaseCheck> Checks, string? Problem) Each(StructuralModel model, IDesignForces forces, ColumnBaseConnection c, IReadOnlyList<MemberEndForces>? ends = null)
    {
        var (b, problem) = Build(model, c);
        if (b is null)
        {
            return ([], problem);
        }

        var lying = model.Members.First(m => m.Id == c.Column).Section.AxisOnLocalY == SectionAxis.Y;
        List<ColumnBaseCheck> checks;
        try
        {
            checks = (ends ?? ConnectionForces.At(model, forces, c, ForceFilter.All))
                .Select(e =>
                {
                    var f = e.Forces;
                    var (n, m, v) = (-f.N, Math.Abs(lying ? f.Mz : f.My), Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz));
                    return new ColumnBaseCheck(e.Combination, n, m, v, WithWeld(model, c, n, m, v, WithLug(c, b, n, m, Math.Abs(f.Vy), Math.Abs(f.Vz), Nbr8800ColumnBase.Check(b, n, m, v)))) { Vy = Math.Abs(f.Vy), Vz = Math.Abs(f.Vz) };
                })
                .ToList();
        }
        catch (ArgumentException e)
        {
            // Combinação que a 6.7 não cobre (sem força axial): a base fica não verificada, sem derrubar as outras ligações.
            return ([], $"Ligação {c.Id}: {e.Message}");
        }

        return (checks, checks.Count == 0 ? $"Ligação {c.Id}: sem combinação última com esforços no pilar {c.Column}." : null);
    }

    /// <summary>Posição de todos os chumbadores da base, sem força.</summary>
    internal static TensionGroup Anchors(ColumnBase b)
    {
        var line = (0.5 * b.Anchors - 1) * b.A2;
        return new(2 * b.AnchorArm, line, Math.Sqrt(b.AnchorArm * b.AnchorArm + line * line / 4), 0, 0, b.Anchors / 2);
    }

    /// <summary>
    /// Chumbadores tracionados na combinação, para o cone: com tração líquida e e = M/|N| dentro do braço, todos
    /// (duas linhas a ±a); senão, a linha do lado tracionado, com F_t,Sd em cada um.
    /// </summary>
    internal static TensionGroup Group(ColumnBase b, ColumnBaseCheck x)
    {
        var line = (0.5 * b.Anchors - 1) * b.A2;
        var reach = Math.Sqrt(b.AnchorArm * b.AnchorArm + line * line / 4);
        return x.Axial < 0 && x.Moment <= -x.Axial * b.AnchorArm
            ? new TensionGroup(2 * b.AnchorArm, line, reach, -x.Axial, x.Moment / -x.Axial, b.Anchors / 2)
            : new TensionGroup(0, line, reach, x.Result.AnchorTension * b.Anchors / 2, 0, b.Anchors / 2);
    }

    /// <summary>Pernas de filete da série da base (m), em milímetros pares.</summary>
    internal static readonly double[] WeldLegs = [0.006, 0.008, 0.010, 0.012, 0.014, 0.016];

    /// <summary>
    /// A menor perna da série, a partir da gravada, que passa na conta fechada (<see cref="WithWeld"/>) em todas as combinações
    /// últimas; sem nenhuma que passe, a maior. Não depende da placa nem dos chumbadores.
    /// </summary>
    internal static ColumnBaseConnection WithWeldLeg(StructuralModel model, IDesignForces forces, ColumnBaseConnection c, IReadOnlyList<MemberEndForces>? ends = null)
    {
        bool Holds(ColumnBaseConnection x) => Each(model, forces, x, ends).Checks.All(k => k.Result.Trail.Find(ColumnWeldId) is not { Verdict.Ok: false });
        return WeldLegs.Where(a => a > c.WeldLeg + 1e-9).Select(a => c with { WeldLeg = a }).Prepend(c).FirstOrDefault(Holds) ?? c with { WeldLeg = Math.Max(c.WeldLeg, WeldLegs[^1]) };
    }

    internal const string ColumnWeldId = "nbr8800.base.soldapilar";

    /// <summary>
    /// Solda do pilar na placa (NBR 8800 6.2.5.1, Tabela 8), que a 6.7 não cobre: filete de <see cref="ColumnBaseConnection.WeldLeg"/>
    /// por fora e por dentro das mesas e dos dois lados da alma, como linhas (método elástico). A compressão passa por
    /// contato e só alivia a tração do momento; a cortante fica nos cordões da alma. Faltava: com tração ou momento, a
    /// base passava sem conferir a solda que os elementos finitos verificam (26/12).
    /// </summary>
    private static ColumnBaseResult WithWeld(StructuralModel model, ColumnBaseConnection c, double n, double m, double v, ColumnBaseResult r)
    {
        var column = model.Members.First(x => x.Id == c.Column);
        if (ConnectionChecks.BaseShape(column) is not var (d, _, _, tf, bf))
        {
            return r;
        }

        var minimum = Nbr8800Connections.MinFilletLeg(Math.Min(tf, c.PlateThickness));
        var t = 0.7071 * c.WeldLeg;
        var web = d - 2 * tf;
        var area = t * (4 * bf + 2 * web);
        var inertia = t * (2 * bf * d * d / 4 + 2 * bf * Math.Pow(d / 2 - tf, 2) + 2 * Math.Pow(web, 3) / 12);
        var flange = Math.Max(0, m * d / 2 / inertia - n / area);
        var webStress = Math.Sqrt(Math.Pow(Math.Max(0, m * web / 2 / inertia - n / area), 2) + Math.Pow(v / (2 * web * t), 2));
        var fwRd = 0.6 * 485e3 / Nbr8800.GammaA2;
        var u = Math.Max(Math.Max(flange, webStress) / fwRd, c.WeldLeg < minimum - 1e-9 ? minimum / c.WeldLeg : 0);
        r.Trail.Add(new CalcStep
        {
            Id = ColumnWeldId,
            Title = "Solda do pilar na placa de base",
            Formula = "σ = M·y/I_w − N_c/A_w ≥ 0; τ = V/(2·L_alma·a); √(σ² + τ²) ≤ 0,6·f_w/γ_w2; a ≥ a_mín",
            Symbols = new[]
            {
                new TrailSymbol("a", c.WeldLeg, "m", "perna do filete, todo o contorno"), new TrailSymbol("a_mín", minimum, "m", "perna mínima pela parte menos espessa (Tabela 11)"), new TrailSymbol("I_w", inertia, "m⁴", "linhas pela garganta"),
                new TrailSymbol("σ_mesa", flange, "kN/m²", ""), new TrailSymbol("σ_alma", webStress, "kN/m²", "resultante com τ"), new TrailSymbol("f_w,Rd", fwRd, "kN/m²", ""),
            },
            Value = u,
            Norm = new NormReference("NBR 8800", "2024", "6.2.5.1, Tabela 8, e 6.2.6.2, Tabela 11"),
            Verdict = new TrailVerdict(u <= 1, u),
        });
        r.Trail.Verdict = new TrailVerdict(r.Ok && u <= 1, Math.Max(r.Trail.Verdict?.Utilization ?? 0, u));
        if (u > 1)
            r.Trail.Comment = $"Solda do pilar na placa: aproveitamento {u:F2} com filete de {c.WeldLeg * 1000:0} mm (6.2.5.1; mínimo de {minimum * 1000:0} mm, Tabela 11).";
        return r with { Ok = r.Ok && u <= 1 };
    }

    /// <summary>Espessura da argamassa sob a placa, e_n de 6.7.2.4 (m).</summary>
    // shortcut: 25 mm fixos porque o modelo não grava a argamassa; ler da ligação quando o formato tiver o campo.
    public const double Grout = 0.025;

    /// <summary>Perna do filete de cada lado do dente: o máximo que a borda mais fina permite (NBR 8800, 6.2.6.2), em mm inteiro, ao menos 6 mm.</summary>
    public static double LugWeldLeg(ShearLug lug, double plateThickness) =>
        Math.Max(0.006, Math.Floor(Nbr8800Connections.MaxFilletLeg(Math.Min(lug.Thickness, plateThickness)) * 1000 + 1e-6) / 1000);

    /// <summary>O dente com placa de <paramref name="plateThickness"/> atende a V_y e V_z (<see cref="LugCheck"/>).</summary>
    internal static bool LugHolds(ColumnBaseConnection c, ShearLug lug, double plateThickness, double vy, double vz) =>
        LugCheck(c, lug, plateThickness, vy, vz).Ok;

    /// <summary>
    /// Com dente de cisalhamento, a cortante que o atrito não leva (6.7.2.3) vai toda para o dente (6.7.2.4): a base passa se
    /// só a cortante falhava e o dente atende. O dente fica no plano x–z do pilar (normal y): a cortante y apoia na face dele
    /// (6.7.2.4, com t_pv,min), a z só na borda (σ_c,Rd·(b_v − e_n)·t_pv), as duas somadas linearmente; o filete dos dois lados
    /// leva a cortante e o momento V_y·(e_n + (b_v − e_n)/2) como binário entre os dois cordões (6.2.5.1).
    /// </summary>
    private static ColumnBaseResult WithLug(ColumnBaseConnection c, ColumnBase b, double n, double m, double vy, double vz, ColumnBaseResult r)
    {
        var v = Math.Sqrt(vy * vy + vz * vz);
        if (r.Ok || c.ShearLug is not { } lug || v <= r.ShearResistance || Nbr8800ColumnBase.Check(b, n, m, 0) is not { Ok: true } rest)
        {
            return r;
        }

        r = rest; // com o dente, o atrito sai da conta
        var check = LugCheck(c, lug, c.PlateThickness, vy, vz);
        foreach (var s in check.Steps)
        {
            r.Trail.Add(s);
        }

        r.Trail.Verdict = new TrailVerdict(check.Ok, Math.Max(r.Trail.Verdict?.Utilization ?? 0, check.Utilization));
        r.Trail.Comment = check.Ok ? "Cortante no dente de cisalhamento (6.7.2.4); demais condições de 6.7.1.5 atendidas." : check.Comment;
        return r with { Ok = check.Ok };
    }

    /// <summary>
    /// O dente com placa de base de <paramref name="plateThickness"/> sob V_y (na face) e V_z (na borda): concreto, espessura
    /// mínima (6.7.2.4) e solda (6.2.5.1), como descrito em <see cref="WithLug"/>.
    /// </summary>
    internal static (bool Ok, double Utilization, IReadOnlyList<CalcStep> Steps, string Comment) LugCheck(ColumnBaseConnection c, ShearLug lug, double plateThickness, double vy, double vz)
    {
        var v = Math.Sqrt(vy * vy + vz * vz);
        var (face, tmin, _) = Nbr8800ColumnBase.ShearLug(lug.Depth, lug.Width, Grout, c.Fck, ConnectionMaterials.Steel(c.PlateSteel), vy, plateThickness);
        var edge = face.Resistance / lug.Width * lug.Thickness;
        var bearing = vy / face.Resistance + vz / edge;
        var leg = LugWeldLeg(lug, plateThickness);
        var moment = vy * (Grout + (lug.Depth - Grout) / 2);
        // Cada cordão: força por metro do binário (braço entre os centros das gargantas, t + 2·d_w/3) e da cortante.
        var (qm, qv) = (moment / ((lug.Thickness + 2 * leg / 3) * lug.Width), v / (2 * lug.Width));
        var weld = Nbr8800Connections.FilletWeld(leg, 2 * lug.Width, 485e3, force: Math.Sqrt(qm * qm + qv * qv) * 2 * lug.Width);
        weld.Trail.Id = "nbr8800.base.soldadente";
        weld.Trail.Title = "Solda do dente de cisalhamento na placa de base";
        var steps = new List<CalcStep> { face.Trail };
        if (vz > 1e-9)
        {
            steps.Add(new CalcStep
            {
                Id = "nbr8800.base.dente.borda",
                Title = "Dente de cisalhamento: cortante no plano dele, pela borda",
                Formula = "V_y/V_Rd,face + V_z/V_Rd,borda ≤ 1; V_Rd,borda = σ_c,Rd·(b_v − e_n)·t_pv",
                Value = edge,
                Unit = "kN",
                Norm = Nbr8800.Ref("6.7.2.4"),
                Verdict = new TrailVerdict(bearing <= 1 + 1e-9, bearing),
            });
        }

        steps.Add(weld.Trail);
        var ok = bearing <= 1 + 1e-9 && tmin <= lug.Thickness && tmin <= plateThickness && weld.Trail.Verdict!.Ok;
        var worst = new[] { bearing, tmin / lug.Thickness, weld.Trail.Verdict!.Utilization }.Max();
        return (ok, worst, steps,
            $"Dente de cisalhamento insuficiente (6.7.2.4): aproveitamento {bearing:F2} no concreto, t_pv,min = {tmin * 1000:F1} mm, solda {weld.Trail.Verdict.Utilization:F2}.");
    }
}
