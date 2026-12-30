using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Timber;

/// <summary>
/// Duas verificações da NBR 7190-1:2022 que olham além da combinação da própria barra: a força de 1 kN de obra nas peças
/// de cobertura (10.2.1) e a força e a rigidez que a barra dá às peças comprimidas que ela trava (6.6.2 e 6.6.3).
/// </summary>
internal sealed class TimberRoof
{
    /// <summary>Verificação de 1 kN por fazer: a fonte não separa os esforços das cargas permanentes.</summary>
    public const string Pending = "MADEIRA_CARGA_DE_OBRA";

    private const double Gamma = 1.4;
    private const double MinSpan = 0.70;

    private readonly StructuralModel _model;
    private readonly IDesignForces _forces;
    private readonly IReadOnlyList<string> _ultimate;
    private readonly LateralBracing _bracing;
    private readonly IReadOnlyList<string> _permanent;
    private readonly HashSet<int> _held;
    private readonly ILookup<int, int> _at;

    public TimberRoof(StructuralModel model, IDesignForces forces, IReadOnlyList<string> ultimate)
    {
        (_model, _forces, _ultimate) = (model, forces, ultimate);
        _permanent = model.LoadCases.Where(c => c is { Nature: LoadNature.Permanent, Imperfection: null }).Select(c => c.Name).ToList();
        _held = model.Supports.Select(s => s.Node.Id).Concat(model.Shells.SelectMany(s => s.Nodes).Select(n => n.Id)).ToHashSet();
        _at = model.Members.SelectMany(m => new[] { (Node: m.Start.Id, m.Id), (Node: m.End.Id, m.Id) }).ToLookup(t => t.Node, t => t.Id);
        // R_cd = M/(2h/3) na borda comprimida da viga retangular em pé (6.6.3); as outras seções só travam a compressão.
        _bracing = new LateralBracing(model, forces, ultimate, s => TimberMemberDesigner.Solid.Of(s) is { Circle: false } r && r.H > r.B ? (2 * r.H / 3, false) : null,
            m => m.Material.Kind == MaterialKind.Timber && Strengths(m) is not null, Bracing);
    }

    private TimberStrengths? Strengths(Member m)
    {
        try
        {
            return TimberMemberDesigner.ClassOf(m.Material) is { } t && TimberCriteria.For(_model, m) is var c ? Nbr7190.Strengths(t, c.Load, c.Moisture, c.Product, c.Kmod3) : null;
        }
        catch (FormatException)
        {
            return null; // critério inválido: a própria peça já sai com o erro
        }
    }

    private (double Force, double Stiffness) Bracing(Member m, bool alongY, double n, double moment, double spacing, double lb, double h0, double cd, int count)
    {
        var l1 = n > 0 ? spacing : lb;
        return Nbr7190.Bracing(n + (moment > 0 ? moment / h0 : 0), Strengths(m)!.E0ef, alongY ? m.Section.InertiaZ : m.Section.InertiaY, l1, count + 1);
    }

    /// <summary>
    /// Junta a verificação da barra com a força do contraventamento somada aos esforços dela (6.6.4), nos dois sentidos.
    /// </summary>
    public MemberCheckResult WithBracing(Member brace, MemberCheckResult result, double length)
    {
        if (result.Checks.Count == 0 || result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error) || _bracing.Of(brace) is not { } d || Strengths(brace) is not { } s)
            return result;
        var signs = brace.AxialLimit == AxialLimit.TensionOnly ? "+" : "+-";
        var names = signs.SelectMany(sign => _ultimate.Select(c => sign + c)).ToList();
        var loaded = new Added(names, name => _forces.Stations(brace.Id, name[1..]).Select(f => f with { N = f.N + (name[0] == '+' ? d.Force : -d.Force) }).ToList());
        if (Worst(brace, loaded, length) is not { } worst)
            return result;
        var provided = s.E0ef * brace.Section.Area / brace.Length;
        var norm = Nbr7190.Ref(d.M > 0 ? "6.6.3" : "6.6.2");
        var u = Math.Max(worst.Utilization, d.Stiffness / provided);
        var trail = new CalcStep
        {
            Id = "nbr7190.contraventamento",
            Title = $"Contraventamento da barra {d.Supported} no nó {d.Node.Id}",
            Formula = d.M > 0 ? "F_1d = (N_d + R_cd)/150, R_cd = 1,5·M_d/h" : "F_1d = N_d/150",
            Symbols = d.M > 0
                ? [new("N_d", d.N, "kN", "compressão na peça travada"), new("M_d", d.M, "kN·m", "momento na peça travada, no nó"), new("h", 1.5 * d.H0, "m", "altura da peça travada")]
                : [new("N_d", d.N, "kN", "compressão na peça travada")],
            Value = d.Force,
            Unit = "kN",
            Norm = norm,
            Comment = $"Somada aos esforços da barra na combinação {worst.Combination[1..]} (6.6.4).",
            Verdict = new TrailVerdict(u <= 1, u),
        };
        trail.Add(worst.Trail);
        trail.Add(new CalcStep
        {
            Id = "nbr7190.contraventamento.rigidez",
            Title = $"Rigidez do contraventamento da barra {d.Stiffest}",
            Formula = "K_br,1,mín = 2·α_m·π²·E_0,ef·I_2/L_1³ ≤ E_0,ef·A/L",
            Symbols = [new("K_br,1,mín", d.Stiffness, "kN/m", "rigidez exigida, com α_m = 1 + cos(π/m)")],
            Value = provided,
            Unit = "kN/m",
            Norm = Nbr7190.Ref("6.6.2", "Tabela 9"),
            Comment = "Rigidez axial da barra, sem a das ligações nem a do ponto em que ela se ancora.",
            Verdict = new TrailVerdict(d.Stiffness <= provided, d.Stiffness / provided),
        });
        return result with { Checks = result.Checks.Append(new MemberCheck("nbr7190.contraventamento", "Contraventamento", norm, worst.Combination[1..], brace.Start.Id == d.Node.Id ? 0 : brace.Length, u, trail)).ToList() };
    }

    /// <summary>
    /// Junta a verificação com 1 kN no pior ponto do vão mais a carga permanente (10.2.1), nas terças e nas vigas inclinadas
    /// (caibros, pernas) com vão acima de 70 cm.
    /// </summary>
    /// <remarks>
    /// shortcut: a obra é uma viga biapoiada com a carga no próprio ponto (1 kN·x·(L − x)/L); na ponta em que a permanente
    /// já dá momento, soma o engastamento perfeito, 4/27·Q·L, o maior de qualquer continuidade. A divisão entre barras
    /// vizinhas pede a posição móvel na análise.
    /// </remarks>
    public MemberCheckResult WithConstructionLoad(Member m, MemberCheckResult result, double length)
    {
        if (length <= MinSpan || result.Checks.Count == 0 || result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error))
            return result;
        var r = m.LocalAxes();
        var (axis, y, z) = (Math.Abs(r[0, 2]), Math.Abs(r[1, 2]), Math.Abs(r[2, 2]));
        var slope = axis / Math.Max(1e-9, Math.Sqrt(1 - axis * axis));
        // Longarina de fechamento tem o z local deitado; a viga em nível é de piso.
        var roof = _model.EffectiveDesign(m).Role switch
        {
            MemberRole.Purlin => slope <= 1.75 && z >= 0.3,
            MemberRole.Beam => slope is >= 0.03 and <= 1.75,
            _ => false,
        };
        if (!roof)
            return result;
        var dead = new List<SectionForces>();
        foreach (var x in Enumerable.Range(0, 21).Select(i => m.Length * i / 20))
        {
            var sum = new SectionForces(x, 0, 0, 0, 0, 0, 0);
            foreach (var c in _permanent)
            {
                if (_forces.CaseForcesAt(m.Id, c, x) is not { } f)
                    return result with
                    {
                        Notes = result.Notes.Append(new(CriteriaIssueKind.Note, Pending, "Falta verificar a força de 1 kN de obra no meio do vão com a carga permanente: os esforços por caso de carga não estão disponíveis.", Nbr7190.Ref("10.2.1"))).ToList(),
                    };
                sum = new(x, sum.N + f.N, sum.Vy + f.Vy, sum.Vz + f.Vz, sum.T + f.T, sum.My + f.My, sum.Mz + f.Mz);
            }

            dead.Add(sum);
        }

        bool Free(Node n) => _at[n.Id].Count() == 1 && !_held.Contains(n.Id);
        var tip = (Free(m.Start), Free(m.End)) switch { (true, false) => m.Start, (false, true) => m.End, _ => null };
        var whole = length <= m.Length + 1e-6;
        double Arm(double x, bool hogging)
        {
            if (!whole)
                return length / 4; // barra dentro de uma peça maior: o pior ponto da peça
            if (tip is not null)
                return tip == m.Start ? x : length - x;
            return (x < 1e-9 || x > length - 1e-9) && hogging ? 4.0 / 27 * length : x * (length - x) / length;
        }

        const double q = 1.0;
        var tiny = 1e-6 * m.Section.Area;
        var stations = dead.Select(f => new SectionForces(f.X, Gamma * f.N - Gamma * q * axis, Gamma * (Math.Abs(f.Vy) + q * y), Gamma * (Math.Abs(f.Vz) + q * z), Gamma * f.T,
            Gamma * (Math.Abs(f.My) + q * z * Arm(f.X, Math.Abs(f.My) > tiny)), Gamma * (Math.Abs(f.Mz) + q * y * Arm(f.X, Math.Abs(f.Mz) > tiny)))).ToList();
        const string name = "1,4·G + 1,4·Q (1 kN de obra)";
        if (Worst(m, new Added([name], _ => stations), length) is not { } worst)
            return result;
        var trail = new CalcStep
        {
            Id = "nbr7190.obra",
            Title = "Força de 1 kN de obra",
            Formula = "1,4·G + 1,4·Q, com Q = 1 kN na posição mais desfavorável",
            Symbols = [new("Q", q, "kN", "força vertical de uma pessoa na obra"), new("L", length, "m", "vão, acima de 0,70 m")],
            Value = worst.Utilization,
            Norm = Nbr7190.Ref("10.2.1"),
            Comment = "Vão como viga biapoiada, sem as outras cargas variáveis e com a classe de carregamento do critério.",
            Verdict = new TrailVerdict(worst.Utilization <= 1, worst.Utilization),
        };
        trail.Add(worst.Trail);
        return result with { Checks = result.Checks.Append(new MemberCheck("nbr7190.obra", "Força de 1 kN de obra", Nbr7190.Ref("10.2.1"), name, worst.X, worst.Utilization, trail) { Forces = worst.Forces }).ToList() };
    }

    /// <summary>A verificação de resistência ou estabilidade mais solicitada da barra com outros esforços.</summary>
    private MemberCheck? Worst(Member m, IDesignForces forces, double length) =>
        TimberMemberDesigner.CheckMember(_model, m, forces, forces.Combinations.Select(c => c.Name).ToList(), length).Checks
            .Where(c => !c.Id.Contains("esbeltez", StringComparison.Ordinal)).MaxBy(c => c.Utilization);

    /// <summary>Esforços últimos montados aqui, sem flecha.</summary>
    private sealed class Added(IReadOnlyList<string> names, Func<string, IReadOnlyList<SectionForces>> stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = names.Select(n => new DesignCombination(n, true)).ToList();

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations(combination);
    }
}
