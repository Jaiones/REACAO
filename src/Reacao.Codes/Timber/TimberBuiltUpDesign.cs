using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Timber;

/// <summary>
/// Peças compostas e ligações de madeira gravadas no modelo (formato 40) ligadas à verificação: viga composta pelo
/// método γ (NBR 7190-1:2022, 6.7.2), coluna de peças afastadas (6.8.2) e ligações no nó por pinos (7.2) ou entalhe
/// (6.2.8 e 6.4.1). Os cálculos são os de <see cref="Nbr7190Composite"/> e <see cref="Nbr7190Connections"/>; aqui só se
/// montam os dados a partir do registro, do material e dos esforços.
/// </summary>
internal static class TimberBuiltUpDesign
{
    private const double Noise = 1e-6;

    /// <summary>Viga composta pelo método γ (6.7.2): K_u nos estados-limite últimos, K_ser na flecha; nula sem o espaçamento dos pinos.</summary>
    internal static CompositeBeam? GammaBeam(MemberTimberBuiltUp b, TimberClass timber, double length, bool service)
    {
        double spacing = 0, slip = 1;
        if (b.Fastener.Type != TimberFastenerType.Glued)
        {
            if (b.SpacingMin is not { } min)
                return null;
            spacing = Nbr7190Composite.EffectiveSpacing(min, b.SpacingMax ?? min);
            slip = Nbr7190Composite.SlipModulus(timber.Density, b.Fastener.Diameter,
                b.Fastener.Type == TimberFastenerType.Nail ? SlipConnector.NailWithoutPredrilling : SlipConnector.Dowel);
            if (!service)
                slip = Nbr7190Composite.UltimateSlip(slip);
        }

        CompositeLayer Layer(TimberLayer l, bool flange) => new(timber.E0Mean, l.B, l.H, flange ? spacing : 0, slip);
        return Nbr7190Composite.GammaMethod(Layer(b.Layers[0], true), Layer(b.Layers[1], false), b.Layers.Count > 2 ? Layer(b.Layers[2], true) : null, length);
    }

    /// <summary>
    /// Viga composta (6.7.2): tensões normais de cada camada pelo momento M_y, cisalhamento na alma pela cortante V_z e a
    /// força num conector da mesa superior (nota). L_ef = comprimento da barra (biapoiada); E = E_0,med da classe e
    /// K_u = 2/3·K_ser da Tabela 17 com a densidade da classe como ρ_med. A cola entra como ligação rígida (γ = 1).
    /// </summary>
    public static (List<MemberCheck> Checks, List<CriteriaIssue> Notes) Beam(MemberTimberBuiltUp b, TimberClass timber, TimberStrengths s,
        double length, IReadOnlyList<(string C, SectionForces F)> all)
    {
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        if (GammaBeam(b, timber, length, service: false) is not { } beam)
            return (checks, [new(CriteriaIssueKind.Error, "MADEIRA_COMPOSTA_DADOS", $"Viga composta da barra {b.Member}: falta o espaçamento dos pinos.")]);

        void Add(string title, (string C, SectionForces F) at, CalcStep trail) =>
            checks.Add(new MemberCheck(trail.Id, title, trail.Norm!, at.C, at.F.X, trail.Verdict!.Utilization, trail) { Forces = at.F });
        TrailSymbol[] Common() =>
        [
            new("(EI)_ef", beam.Stiffness, "kN·m²", "rigidez efetiva"), new("γ_1", beam.Gamma[0], "", "mesa superior"),
            new("γ_3", beam.Gamma[2], "", "mesa inferior"), new("L_ef", length, "m", "vão (biapoiada)"),
        ];

        var bent = all.MaxBy(t => Math.Abs(t.F.My));
        if (bent.F.My != 0)
            Add("Flexão da viga composta", bent, Nbr7190.Stress("nbr7190.composta.flexao", "Viga composta: tensão normal", "σ_i + σ_m,i = (γ_i·E_i·a_i + 0,5·E_i·h_i)·M_d/(EI)_ef ≤ f_m,d",
                "6.7.2", beam.MaxStress(bent.F.My).Max(), s.Fmd, "σ_máx", "f_m,d", [.. Common(), new("M_d", Math.Abs(bent.F.My), "kN·m", "momento")]));
        var sheared = all.MaxBy(t => Math.Abs(t.F.Vz));
        if (sheared.F.Vz != 0)
        {
            Add("Cisalhamento na alma", sheared, Nbr7190.Stress("nbr7190.composta.cisalhamento", "Viga composta: cisalhamento na alma", "τ_2,máx ≤ f_v0,d",
                "6.7.2 e 6.4.2", beam.WebShear(sheared.F.Vz), s.Fvd, "τ_2,máx", "f_v0,d", [.. Common(), new("V_d", Math.Abs(sheared.F.Vz), "kN", "cortante")]));
            if (b.Fastener.Type != TimberFastenerType.Glued)
                notes.Add(new(CriteriaIssueKind.Note, "MADEIRA_COMPOSTA_CONECTOR",
                    $"Força num conector da mesa superior: F_1 = γ_1·E_1·A_1·a_1·s_ef·V_d/(EI)_ef = {beam.ConnectorForce(1, sheared.F.Vz):0.##} kN; verifique o pino pela 7.2.", Nbr7190.Ref("6.7.2")));
        }

        if (all.Any(t => Math.Abs(t.F.N) > Noise || Math.Abs(t.F.Mz) > Noise || Math.Abs(t.F.Vy) > Noise || Math.Abs(t.F.T) > Noise))
            notes.Add(new(CriteriaIssueKind.Error, "MADEIRA_COMPOSTA_ESFORCOS", "Viga composta verificada só para M_y e V_z: força normal, M_z, V_y e torção ainda não."));
        notes.Add(new(CriteriaIssueKind.Note, "MADEIRA_COMPOSTA_VIGA",
            "Viga composta pelo método γ com L_ef igual ao comprimento da barra (biapoiada), E_0,med da classe e K_u = 2/3·K_ser com a densidade da classe; a cola é ligação rígida.", Nbr7190.Ref("6.7.2 e 7.1.12")));
        return (checks, notes);
    }

    /// <summary>Fator η da Tabela 12 pelo elemento de ligação; nulo fora da tabela (parafuso com chapas laterais).</summary>
    public static double? Eta(MemberTimberBuiltUp b, TimberLoadClass load)
    {
        var fastening = b.Fastener.Type switch
        {
            TimberFastenerType.Glued => "colado",
            TimberFastenerType.Nail or TimberFastenerType.Screw => "pregado",
            _ => "parafusado",
        };
        try
        {
            return Nbr7190Composite.Eta(b.Interposed, fastening, load is TimberLoadClass.Permanent or TimberLoadClass.Long);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ligações do modelo nos nós (formato 40), presas à primeira barra de cada ligação. Pinos: a força é a maior |N| da
    /// barra <c>Members[0]</c> na ponta do nó, F_v,Rk pelas Tabelas 18 ou 19 com o embutimento das duas peças (a segunda a
    /// α das fibras, α entre as barras) e R_d de 7.2. Entalhe: a barra <c>Members[0]</c> é a perna, <c>Members[1]</c> o banzo.
    /// </summary>
    public static Dictionary<int, (List<MemberCheck> Checks, List<CriteriaIssue> Notes)> Joints(StructuralModel model, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        var result = new Dictionary<int, (List<MemberCheck>, List<CriteriaIssue>)>();
        foreach (var j in model.TimberJoints)
        {
            var members = j.Members.Select(id => model.Members.FirstOrDefault(m => m.Id == id)).ToList();
            if (members.Count < 2 || members.Any(m => m is null))
                continue;
            var (first, second) = (members[0]!, members[1]!);
            if (!result.TryGetValue(first.Id, out var bucket))
                result[first.Id] = bucket = ([], []);
            void Error(string message) => bucket.Item2.Add(new(CriteriaIssueKind.Error, "MADEIRA_LIGACAO_DADOS", $"Ligação {j.Id} no nó {j.Node}: {message}"));
            if (TimberMemberDesigner.ClassOf(first.Material) is not { } t1 || TimberMemberDesigner.ClassOf(second.Material) is not { } t2)
            {
                Error("as duas barras precisam de classe de madeira da NBR 7190-1.");
                continue;
            }

            TimberCriteria criteria;
            try
            {
                criteria = TimberCriteria.For(model, first);
            }
            catch (FormatException e)
            {
                Error(e.Message);
                continue;
            }

            var s1 = Nbr7190.Strengths(t1, criteria.Load, criteria.Moisture, criteria.Product, criteria.Kmod3);
            var s2 = Nbr7190.Strengths(t2, criteria.Load, criteria.Moisture, criteria.Product, criteria.Kmod3);
            var angle = Angle(first, second, j.Node);
            var atNode = first.Start.Id == j.Node ? 0.0 : first.Length;
            var ends = combinations.SelectMany(c => forces.Stations(first.Id, c).Select(f => (C: c, F: f)))
                .Where(t => Math.Abs(t.F.X - atNode) <= 1e-6 * first.Length + 1e-9).ToList();
            if (ends.Count == 0)
                continue;
            var worst = ends.MaxBy(t => Math.Abs(t.F.N));
            var force = Math.Abs(worst.F.N);
            void Add(string title, CalcStep trail) =>
                bucket.Item1.Add(new MemberCheck(trail.Id, title, trail.Norm!, worst.C, worst.F.X, trail.Verdict!.Utilization, trail) { Forces = worst.F });

            if (j.Kind == TimberJointKind.Notch)
            {
                if (j.Depth is not { } depth || j.Heel is not { } heel || Solid(second) is not { } width)
                {
                    Error("o entalhe precisa da profundidade e do comprimento do dente, e o banzo de seção retangular.");
                    continue;
                }

                var (compression, shear) = Nbr7190Connections.Notch(force, angle, width, depth, heel, s2.Fc0d, s2.Fvd);
                Add($"Entalhe (ligação {j.Id})", compression);
                Add($"Entalhe (ligação {j.Id})", shear);
                continue;
            }

            if (j.Fastener is not { Type: not TimberFastenerType.Glued } f || j.Count <= 0 || j.T1 is not { } th1 || (j.ShearPlanes == 2 ? j.T2 : j.T1) is not { } th2)
            {
                Error("a ligação por pinos precisa do pino, da quantidade e das espessuras t1 (e t2 no corte duplo).");
                continue;
            }

            var nail = f.Type is TimberFastenerType.Nail or TimberFastenerType.Screw && f.Diameter < 0.008;
            double Embed(TimberClass tc, double a) => nail
                ? Nbr7190Connections.NailEmbedment(Nbr7190Connections.CharacteristicDensity(tc.Density), f.Diameter, j.Predrilled)
                : Nbr7190Connections.BoltEmbedment(Nbr7190Connections.CharacteristicDensity(tc.Density), f.Diameter, a, Species(tc));
            var fe1 = Embed(t1, 0);
            var fe2 = Embed(t2, angle);
            var my = Nbr7190Connections.PinMoment(f.Fu, f.Diameter);
            var pin = j.ShearPlanes == 2
                ? Nbr7190Connections.DoubleShear(fe1, fe2, th1, th2, f.Diameter, my)
                : Nbr7190Connections.SingleShear(fe1, fe2, th1, th2, f.Diameter, my);
            var step = Nbr7190Connections.Joint(pin, j.ShearPlanes, j.Count, Nbr7190.Kmod1(criteria.Load), Nbr7190.Kmod2(criteria.Moisture), force,
                f.Diameter, Math.Min(th1, th2), nail, j.Predrilled);
            Add($"Ligação por pinos (ligação {j.Id})", step);
            bucket.Item2.Add(new(CriteriaIssueKind.Note, "MADEIRA_LIGACAO_PINOS",
                $"Ligação {j.Id}: força da barra {first.Id} no nó {j.Node} (maior |N|), todos os pinos numa linha na direção do esforço (n_ef de 7.1.7) e densidade da classe como ρ_med.", Nbr7190.Ref("7.1.7 e 7.2")));
            // O arquivo não guarda a posição dos pinos: espaçamentos e bordas da Tabela 14 ficam com o usuário.
            bucket.Item2.Add(new(CriteriaIssueKind.Note, "MADEIRA_LIGACAO_ESPACAMENTOS",
                $"Ligação {j.Id}: espaçamentos entre pinos e distâncias às bordas e às extremidades (Tabela 14) não verificados; o cortante da barra no nó não entra na força.", Nbr7190.Ref("7.1.10")));
        }

        return result;
    }

    private static TimberSpecies Species(TimberClass c) => c.Name.StartsWith('C') ? TimberSpecies.Softwood : TimberSpecies.Hardwood;

    /// <summary>Largura b da seção retangular (dimensão em y local), pelas propriedades.</summary>
    private static double? Solid(Member m)
    {
        var s = m.Section;
        if (!(s.Area > 0 && s.InertiaZ > 0))
            return null;
        var b = Math.Sqrt(12 * s.InertiaZ / s.Area);
        return double.IsFinite(b) ? b : null;
    }

    /// <summary>Ângulo agudo entre os eixos das duas barras (rad).</summary>
    private static double Angle(Member a, Member b, int node)
    {
        static (double, double, double) Dir(Member m, int node)
        {
            var (p, q) = m.Start.Id == node ? (m.Start, m.End) : (m.End, m.Start);
            var (x, y, z) = (q.X - p.X, q.Y - p.Y, q.Z - p.Z);
            var l = Math.Sqrt(x * x + y * y + z * z);
            return (x / l, y / l, z / l);
        }

        var (ax, ay, az) = Dir(a, node);
        var (bx, by, bz) = Dir(b, node);
        return Math.Acos(Math.Clamp(Math.Abs(ax * bx + ay * by + az * bz), 0, 1));
    }
}
