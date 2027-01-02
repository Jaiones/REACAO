using System.Collections.Concurrent;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Parte da fachada para perfis formados a frio pela NBR 14762:2010 (roteiro 4.1a): U simples, U enrijecido, Z simples,
/// Z enrijecido e cartola de catálogo, em pé, pelo método da seção efetiva. No Z a flexão é em torno do eixo perpendicular à
/// alma (carga no plano da alma, M_e de 9.8.2.2 para seção ponto-simétrica). Na cartola a flexão em x é em torno do eixo
/// perpendicular ao de simetria: M_e pelo Anexo E, verificada para cada sinal do momento. Tração (9.6), compressão com a distorcional (9.7), flexão em x
/// (9.8.2), cortante (9.8.3), momento com cortante (9.8.4) e flexão composta (9.9). N_dist e M_dist saem das faixas
/// finitas (ADR 0054), guardadas por perfil; k_ℓ sai das Tabelas 9 e 12.
/// </summary>
internal static class ColdFormedMemberDesigner
{
    private static readonly ConcurrentDictionary<string, (double? NDist, double? MDist, double? MDistDown)> StripCache = new();

    // A curva só depende do perfil e do tipo de flexão: as terças iguais de um galpão a calculam uma vez (Lazy:
    // verificadas em paralelo, as outras esperam a primeira em vez de repetir a conta).
    private static readonly ConcurrentDictionary<(string Shape, string Bending), Lazy<SignatureCurve>> Curves = new();

    private static SignatureCurve Curve(Shape shape, string bending, Func<StripSection> strips, double e) =>
        Curves.GetOrAdd((shape.Key, bending), _ => new(() => FiniteStrip.Signature(strips(), MinHalfWave, MaxHalfWave, e: e))).Value;

    /// <summary>Faixa de meias ondas da curva de assinatura (m).</summary>
    private const double MinHalfWave = 0.02, MaxHalfWave = 3.0;

    internal delegate void AddCheck(string id, string title, NormReference reference, (string C, SectionForces F) at, CalcStep trail);

    /// <summary>
    /// Perfil formado a frio que a fachada verifica: cotas nominais (b_w, b_f, D, t), casos das Tabelas 9 e 12, forma da
    /// FLT (9.8.2.2), seção para a compressão e a linha média para as faixas finitas.
    /// </summary>
    internal sealed record Shape(string Name, string Key, double Bw, double Bf, double D, double T, double InnerRadius,
        LocalBucklingCase Local, FlexuralLocalCase? FlexLocal, LateralBucklingShape Lateral, CompressionSection Section, Func<StripSection> Strips)
    {
        /// <summary>Número de almas que resistem ao cortante (9.8.3): 2 na cartola.</summary>
        public int Webs { get; init; } = 1;

        /// <summary>
        /// Cantoneira: só força axial, compressão pelo método da largura efetiva (9.2.2, abas AL em
        /// <see cref="CompressionSection.Elements"/>) nos eixos principais, com o maior comprimento de flambagem nos dois.
        /// </summary>
        public bool AxialOnly { get; init; }

        /// <summary>
        /// Dois U soldados que trabalham juntos: metade da seção composta por peça, para a flambagem global, a FLT e a
        /// esbeltez; nulo no perfil sozinho, que usa <see cref="Section"/>.
        /// </summary>
        public CompressionSection? Global { get; init; }

        /// <summary>Dois Ue em caixão com solda contínua: os enrijecedores ficam presos um no outro e não há modo distorcional.</summary>
        public bool Closed { get; init; }

        /// <summary>Verifica M_z (9.8.2 em torno do eixo vertical, nos dois sentidos): U, U enrijecido, cartola e Z.</summary>
        public bool MinorAxis { get; init; }

        /// <summary>U e U enrijecido: j do Anexo E para M_z (o eixo vertical é perpendicular ao de simetria); nulo na cartola.</summary>
        public double? MinorJ { get; init; }

        /// <summary>Cartola: j do Anexo E e as faixas com as abas comprimidas (momento negativo); nulo nas demais.</summary>
        public (double J, bool ShearCenterAbove, Func<StripSection> StripsDown)? Hat { get; init; }
    }

    /// <summary>U simples, U enrijecido, Z simples, Z enrijecido e cartola; nulo para os demais.</summary>
    internal static Shape? ShapeOf(ColdFormedSectionBase section, SectionProperties p)
    {
        // U: eixo x (horizontal) é o de simetria; o centro de cisalhamento fica do lado da alma.
        CompressionSection Channel() => new(p.Area, p.Ix, p.Iy, p.J, p.Cw ?? 0, SectionSymmetry.MonoX, X0: (p.ShearCenterX ?? p.CentroidX) - p.CentroidX);
        // Z: ponto-simétrico, centro de cisalhamento no centroide; flambagem pelos eixos principais.
        CompressionSection Zee() => new(p.Area, p.I1, p.I2, p.J, p.Cw ?? 0);
        // Chave com todas as medidas: dois perfis do usuário com o mesmo nome e medidas diferentes não podem dividir o cache.
        var key = $"{section.Name}|{section.T}|{section.InnerRadius}|{p.Area}|{p.Ix}|{p.Iy}";
        CompressionSection Angle(ColdFormedAngleSection a)
        {
            double dx = (p.ShearCenterX ?? p.CentroidX) - p.CentroidX, dy = (p.ShearCenterY ?? p.CentroidY) - p.CentroidY;
            double c = Math.Cos(p.PrincipalAngle), s = Math.Sin(p.PrincipalAngle);
            double u = dx * c + dy * s, v = -dx * s + dy * c;
            var flat = a.T + a.InnerRadius;
            var mono = Math.Abs(v) < 1e-6 * Math.Max(a.A, a.B);
            return new CompressionSection(p.Area, p.I1, p.I2, p.J, p.Cw ?? 0, mono ? SectionSymmetry.MonoX : SectionSymmetry.None, X0: u, Y0: mono ? 0 : v)
            {
                Elements = [new PlateElement("aba a", a.A - flat, a.T, PlateGroup.AL3), new PlateElement("aba b", a.B - flat, a.T, PlateGroup.AL3)],
            };
        }

        return section switch
        {
            // Cantoneira dobrada: eixos principais (x = I1, y = I2) e centro de torção no canto. Abas iguais são
            // monossimétricas em relação ao eixo de maior inércia (bissetriz); abas desiguais, assimétricas (9.7.2.3).
            ColdFormedAngleSection a => new("cantoneira dobrada", key + $"|{a.A}|{a.B}", Math.Max(a.A, a.B), Math.Min(a.A, a.B), 0, a.T, a.InnerRadius,
                LocalBucklingCase.PlainChannelOrZ, null, LateralBucklingShape.Symmetric, Angle(a), () => throw new NotSupportedException("Cantoneira sem faixas finitas."))
            {
                AxialOnly = true,
            },
            // Cartola: eixo y (vertical) é o de simetria; mesa no alto, abas embaixo. Linha média: a_m = b_f − t,
            // b_m = b_w − t e c_m = D − t/2 (D medido do canto externo da alma).
            ColdFormedHatSection h => new("cartola", key + $"|{h.Bw}|{h.Bf}|{h.D}", h.Bw, h.Bf, h.D, h.T, h.InnerRadius,
                LocalBucklingCase.LippedChannelZOrHat, null, LateralBucklingShape.Symmetric,
                new(p.Area, p.Ix, p.Iy, p.J, p.Cw ?? 0, SectionSymmetry.MonoY, Y0: (p.ShearCenterY ?? p.CentroidY) - p.CentroidY),
                () => StripSection.Hat(h.Bw - h.T, h.Bf - h.T, h.D - h.T / 2, h.T))
            {
                Webs = 2,
                MinorAxis = true,
                Hat = (Nbr14762Members.HatJ(h.Bf - h.T, h.Bw - h.T, h.D - h.T / 2, h.T, p.Ix), (p.ShearCenterY ?? p.CentroidY) > p.CentroidY,
                    () => StripSection.Hat(h.Bw - h.T, h.Bf - h.T, h.D - h.T / 2, h.T, upsideDown: true)),
            },
            ColdFormedLippedChannelSection u => new("U enrijecido", key + $"|{u.Bw}|{u.Bf}|{u.D}", u.Bw, u.Bf, u.D, u.T, u.InnerRadius,
                LocalBucklingCase.LippedChannelZOrHat, FlexuralLocalCase.LippedChannelOrZ, LateralBucklingShape.Symmetric, Channel(),
                () => StripSection.LippedChannel(u.Bw - u.T, u.Bf - u.T, u.D - u.T / 2, u.T))
            {
                MinorAxis = true,
                MinorJ = Nbr14762Members.ChannelJ(u.Bw - u.T, u.Bf - u.T, u.D - u.T / 2, u.T, p.Iy),
            },
            ColdFormedChannelSection u => new("U simples", key + $"|{u.Bw}|{u.Bf}", u.Bw, u.Bf, 0, u.T, u.InnerRadius,
                LocalBucklingCase.PlainChannelOrZ, FlexuralLocalCase.PlainChannelOrZ, LateralBucklingShape.Symmetric, Channel(),
                () => StripSection.LippedChannel(u.Bw - u.T, u.Bf - u.T / 2, 0, u.T))
            {
                MinorAxis = true,
                MinorJ = Nbr14762Members.ChannelJ(u.Bw - u.T, u.Bf - u.T / 2, 0, u.T, p.Iy),
            },
            ColdFormedLippedZSection z => new("Z enrijecido", key + $"|{z.Bw}|{z.TopFlange}|{z.BottomFlange}|{z.TopLip}|{z.BottomLip}|{z.LipAngleDegrees}",
                z.Bw, Math.Min(z.TopFlange, z.BottomFlange), Math.Min(z.TopLip, z.BottomLip), z.T, z.InnerRadius,
                LocalBucklingCase.LippedChannelZOrHat, FlexuralLocalCase.LippedChannelOrZ, LateralBucklingShape.PointSymmetricZ, Zee(),
                () => StripSection.LippedZ(z.Bw - z.T, z.TopFlange - z.T, z.BottomFlange - z.T, z.TopLip - z.T / 2, z.BottomLip - z.T / 2, z.LipAngleDegrees, z.T))
            {
                MinorAxis = true,
            },
            ColdFormedZSection z => new("Z simples", key + $"|{z.Bw}|{z.TopFlange}|{z.BottomFlange}", z.Bw, Math.Min(z.TopFlange, z.BottomFlange), 0, z.T, z.InnerRadius,
                LocalBucklingCase.PlainChannelOrZ, FlexuralLocalCase.PlainChannelOrZ, LateralBucklingShape.PointSymmetricZ, Zee(),
                () => StripSection.LippedZ(z.Bw - z.T, z.TopFlange - z.T / 2, z.BottomFlange - z.T / 2, 0, 0, 90, z.T))
            {
                MinorAxis = true,
            },
            _ => null,
        };
    }

    /// <summary>
    /// Cantoneira dobrada de abas iguais com flexão (9.8.2), nos eixos principais: o eixo maior (1) é o de simetria, com
    /// M_e = C_b·r_0·√(N_ey·N_ez) de 9.8.2.2 e N_ey pelo eixo menor; no eixo menor (2) não há FLT, porque a barra fletida
    /// em torno do eixo de menor inércia não flamba lateralmente. M_ℓ pela aba como elemento AL (k = 0,43, Tabela 5, a
    /// favor da segurança com o gradiente de tensões). Os momentos locais giram para os eixos principais somando os
    /// módulos das parcelas, porque o sinal não diz qual lado comprime; cortante na aba mais solicitada como alma (9.8.3)
    /// com k_v = 1,2 (borda livre); flexão composta por 9.9 nos eixos principais.
    /// </summary>
    private static void AngleFlexure(Shape shape, SectionProperties p, SteelGrade steel, MemberDesign design, double length,
        IReadOnlyList<(string Combination, SectionForces F)> all, double? nt, double? nt0, double? nc, Func<double, bool> end, AddCheck add, List<CriteriaIssue> notes)
    {
        var (c, s) = (Math.Abs(Math.Cos(p.PrincipalAngle)), Math.Abs(Math.Sin(p.PrincipalAngle)));
        (double M1, double M2) Principal(SectionForces f) => (Math.Abs(f.My) * c + Math.Abs(f.Mz) * s, Math.Abs(f.My) * s + Math.Abs(f.Mz) * c);
        var flat = shape.Bw - (shape.T + shape.InnerRadius);
        var lb = new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }
            .Select(f => (f ?? new FlangeBracing()).Segments(length).Max()).Max();

        double? m1Rd = null, m2Rd = null;
        var a1 = all.MaxBy(t => Principal(t.F).M1);
        if (Principal(a1.F).M1 > 0)
        {
            var w1 = p.W1!.Value;
            var me = Nbr14762Members.ElasticLateralMoment(shape.Section, lb, lb, steel, LateralBucklingShape.Symmetric, design.LateralBuckling?.Cb ?? 1.0);
            var r = Nbr14762Members.Flexure(w1, w1, Nbr14762Members.LocalMoment(0.43, flat, shape.T, w1, steel.E), me, null, steel, Principal(a1.F).M1);
            m1Rd = r.Resistance;
            add("nbr14762.flexao.maior", "Flexão no eixo principal maior", Nbr14762.Ref("9.8.2"), a1, r.Trail);
        }

        var a2 = all.MaxBy(t => Principal(t.F).M2);
        if (Principal(a2.F).M2 > 0)
        {
            var w2 = p.W2!.Value;
            var r = Nbr14762Members.Flexure(w2, w2, Nbr14762Members.LocalMoment(0.43, flat, shape.T, w2, steel.E), null, null, steel, Principal(a2.F).M2);
            m2Rd = r.Resistance;
            add("nbr14762.flexao.menor", "Flexão no eixo principal menor", Nbr14762.Ref("9.8.2"), a2, r.Trail);
        }

        var v = all.MaxBy(t => Math.Max(Math.Abs(t.F.Vy), Math.Abs(t.F.Vz)));
        var vSd = Math.Max(Math.Abs(v.F.Vy), Math.Abs(v.F.Vz));
        if (vSd > 0)
        {
            var step = Nbr14762Members.Shear(flat, shape.T, steel, shear: vSd, bucklingCoefficient: 1.2);
            step.Comment = "Aba paralela ao cortante tomada como alma (9.8.3) com k_v = 1,2 (borda livre).";
            add("nbr14762.cortante", "Cortante na aba", Nbr14762.Ref("9.8.3"), v, step);
        }

        CalcStep? worst = null;
        (string C, SectionForces F) at = default;
        foreach (var t in all)
        {
            var (q1, q2) = Principal(t.F);
            var nRd = t.F.N == 0 ? 1.0 : t.F.N > 0 ? (end(t.F.X) ? nt : nt0) : nc;
            if (nRd is null || (q1 == 0 && q2 == 0) || (t.F.N == 0 && (q1 == 0 || q2 == 0)))
                continue;
            var step = q1 > 0
                ? Nbr14762Members.Combined(t.F.N, nRd.Value, q1, m1Rd!.Value, q2, m2Rd)
                : Nbr14762Members.Combined(t.F.N, nRd.Value, q2, m2Rd!.Value);
            if (worst is null || step.Value > worst.Value)
                (worst, at) = (step, t);
        }

        if (worst is not null)
            add("nbr14762.interacao", "Força axial e flexão", Nbr14762.Ref("9.9"), at, worst);
        notes.Add(new(CriteriaIssueKind.Note, "NBR14762_CANTONEIRA_FLEXAO_EIXOS", "Cantoneira dobrada com flexão nos eixos principais: FLT só no eixo maior (9.8.2.2), M_ℓ pela aba como elemento AL com k = 0,43 e momentos locais girados somando os módulos, a favor da segurança.", Nbr14762.Ref("9.8.2")));
    }

    internal static void Check(
        Shape shape,
        SectionProperties p,
        SteelGrade steel,
        MemberDesign design,
        double length,
        IReadOnlyList<(string Combination, SectionForces F)> all,
        AddCheck add,
        List<CriteriaIssue> notes,
        double? bearing = null,
        bool panel = false,
        Func<string, double, SectionForces?>? forcesAt = null,
        Func<double, double>? toPiece = null,
        double? memberLength = null,
        Func<bool, string, double?>? interiorReaction = null,
        double? netRatio = null,
        double? netCt = null,
        string? netSource = null,
        bool upsideDown = false,
        (bool Start, bool End)? connected = null)
    {
        // Na flexo-tração (9.9), a área líquida da ligação (A_n) vale nas seções das pontas com ligação; fora dela, sem
        // furos, A_n0 = A (9.6.2), e o N_t,Rd é o da seção bruta. O x é o da barra, também quando ela é um trecho da peça:
        // o nó do meio da terça, onde só passa a corrente, não é ponta.
        bool End(double x) => x <= 1e-6 ? connected?.Start ?? true : x >= (memberLength ?? length) - 1e-6 && (connected?.End ?? true);
        (string C, SectionForces F) Max(Func<SectionForces, double> pick) => all.MaxBy(t => pick(t.F));
        var (bw, bf, d, t) = (shape.Bw, shape.Bf, shape.D, shape.T);
        var section = shape.Section;
        var global = shape.Global ?? section;
        var (nDist, mDist, mDistDown) = StripCache.GetOrAdd(shape.Closed ? shape.Key + " fechado" : shape.Key, _ =>
        {
            // Sem enrijecedor de borda não há modo distorcional (9.7.3 e 9.8.2.3 valem para elementos com enrijecedor).
            if (shape.D <= 0 || shape.Closed)
                return (null, null, null);
            double? Moment(string bending, Func<StripSection> strips) =>
                Curve(shape, bending, () => strips().BendingAboutX().Section, steel.E).Distortional?.CriticalStress * strips().BendingAboutX().Wc;
            var m = Moment("Mx", shape.Strips);
            return (Curve(shape, "N", shape.Strips, steel.E).DistortionalForce, m, shape.Hat is { } hat ? Moment("Mx-", hat.StripsDown) : m);
        });

        var tension = Max(f => f.N);
        var compression = Max(f => -f.N);
        double? nt = null, nt0 = null, nc = null;
        if (tension.F.N > 0)
        {
            // A_n/A_g e C_t da ligação das pontas pelo critério (tension.netRatio, tension.ct); sem eles, A_n = A_g e C_t = 1.
            var given = netRatio is not null || netCt is not null;
            var an = (netRatio ?? 1) * p.Area;
            var step = Nbr14762Members.Tension(p.Area, an, an, netCt ?? 1.0, steel, tension.F.N);
            nt = step.Value;
            nt0 = given ? Nbr14762Members.Tension(p.Area, p.Area, p.Area, 1.0, steel, tension.F.N).Value : nt;
            add("nbr14762.tracao", "Tração", Nbr14762.Ref("9.6"), tension, step);
            if (given)
                notes.Add(netSource is null
                    ? new(CriteriaIssueKind.Note, "TRACAO_PELO_CRITERIO", $"Tração com A_n/A_g = {netRatio ?? 1:0.###} e C_t = {netCt ?? 1:0.###} do critério da barra.", Nbr14762.Ref("9.6.2"))
                    : new(CriteriaIssueKind.Note, "TRACAO_PELA_LIGACAO", $"Tração com A_n/A_g = {netRatio ?? 1:0.###} e C_t = {netCt ?? 1:0.###} {netSource}.", Nbr14762.Ref("9.6.2")));
            // Sem os furos, a ruptura da seção líquida (9.6.2) fica por conferir. Abaixo de 5% da resistência bruta, nem com
            // C_t·A_n/A_g = 0,2 a ruptura passa de uns 25% (f_u/1,65 contra f_y/1,10 nos aços do catálogo): só nota.
            else if (tension.F.N / step.Value >= SteelMemberDesigner.NegligibleAxial)
                notes.Add(new(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS", "Tração com área líquida igual à bruta e C_t = 1: os furos das ligações das pontas não foram conferidos. Informe A_n/A_g e C_t no critério (tension.netRatio e tension.ct).", Nbr14762.Ref("9.6.2")));
            else
                notes.Add(new(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS_DESPREZIVEL", "Tração abaixo de 5% da resistência da seção bruta: os furos das pontas não foram conferidos, mas não governam.", Nbr14762.Ref("9.6.2")));
            add("nbr14762.esbeltez.tracao", "Esbeltez da barra tracionada", Nbr14762.Ref("9.6"), tension,
                TensionSlenderness());
        }

        // 9.6.3 com o comprimento destravado e o raio de cada eixo. Na cantoneira e no Z o eixo de menor inércia não é um
        // eixo local da barra: o maior comprimento com o raio mínimo.
        CalcStep TensionSlenderness()
        {
            var (ly, lz) = BucklingLengths.Unbraced(design, length);
            if (shape.AxialOnly || shape.Lateral == LateralBucklingShape.PointSymmetricZ)
                return Nbr14762.TensionSlenderness(Math.Max(ly, lz), p.Rmin);
            var (rx, ry) = (Math.Sqrt(global.Ix / global.Area), Math.Sqrt(global.Iy / global.Area));
            return ly / rx > lz / ry ? Nbr14762.TensionSlenderness(ly, rx) : Nbr14762.TensionSlenderness(lz, ry);
        }

        if (compression.F.N < 0 && !design.SkipBuckling)
        {
            var lengths = new UnbracedLengths(
                (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length),
                BucklingLengths.WeakAxis(design, length),
                BucklingLengths.Torsion(design, length));
            EffectiveSectionData? mse = null;
            if (shape.AxialOnly)
            {
                // Os eixos principais da cantoneira não são os eixos locais da barra: o maior K·L nos dois.
                var kl0 = Math.Max(lengths.Lx, lengths.Ly);
                lengths = lengths with { Lx = kl0, Ly = kl0 };
            }
            else
            {
                var kl = TableOrStrips(() => Nbr14762.LocalCoefficient(shape.Local, bf / bw, d / bw),
                    () => Curve(shape, "N", shape.Strips, steel.E).Local?.CriticalStress / Plate(steel.E, bw, t), "9");
                mse = new EffectiveSectionData(kl, bw, t);
            }

            var r = Nbr14762.Compression(global, lengths, steel, axialForce: -compression.F.N, mse: mse);
            nc = r.Resistance;
            add("nbr14762.compressao", "Compressão", Nbr14762.Ref("9.7.2"), compression, r.Trail);
            // O limite KL/r ≤ 200 entra no status, não só na trilha da compressão.
            if (r.Trail.Steps.FirstOrDefault(c => c.Id == "nbr14762.compressao.esbeltez") is { } slender)
                add("nbr14762.esbeltez.compressao", "Esbeltez da barra comprimida", Nbr14762.Ref("9.7.4"), compression, slender);
            if (nDist is { } nd)
            {
                var dist = Nbr14762.Distortional(p.Area, nd, steel, -compression.F.N);
                nc = Math.Min(nc.Value, dist.Value);
                add("nbr14762.distorcional", "Compressão: distorcional", Nbr14762.Ref("9.7.3"), compression, dist);
            }
        }

        if (shape.AxialOnly)
        {
            if (all.Any(a => a.F.My != 0 || a.F.Mz != 0 || a.F.Vy != 0 || a.F.Vz != 0))
            {
                if (section.Symmetry != SectionSymmetry.MonoX || p.W1 is null || p.W2 is null)
                    notes.Add(new(CriteriaIssueKind.Error, "NBR14762_CANTONEIRA_FLEXAO", $"Flexão e cortante na {shape.Name} de abas desiguais ainda não verificados pela fachada (só força axial).", Nbr14762.Ref("9.8")));
                else
                    AngleFlexure(shape, p, steel, design, length, all, nt, nt0, nc, End, add, notes);
            }

            return;
        }

        // Flexão em x. U e Z são simétricos em relação ao eixo x: um só valor. Na cartola, cada sinal do momento comprime
        // um lado (positivo: a mesa no alto; negativo: as abas), com W_c, k_ℓ, M_dist e C_s próprios.
        double? mxRdPos = null, mxRdNeg = null, m0Pos = null, m0Neg = null;
        Func<string, SectionForces, double?>? mxAtPos = null, mxAtNeg = null;
        // L_b da mesa comprimida: M_y > 0 comprime a mesa de cima (trechos de LateralBuckling.Top), M_y < 0 a de baixo.
        double Lb(FlangeBracing? f) => (f ?? new FlangeBracing()).Segments(length).Max();
        (double Lb, CalcStep Trail, (string C, SectionForces F) At)? single = null;
        foreach (var sagging in new[] { true, false })
        {
            var group = all.Where(a => sagging ? a.F.My > 0 : a.F.My < 0).ToList();
            if (group.Count == 0)
                continue;
            var flange = sagging ? design.LateralBuckling?.Top : design.LateralBuckling?.Bottom;
            var lb = Lb(flange);
            var mx = group.MaxBy(a => Math.Abs(a.F.My));
            var hat = shape.Hat;
            var down = hat is not null && !sagging;
            var strips = down ? hat!.Value.StripsDown : shape.Strips;
            var wc = hat is null ? p.Wx : down ? p.Ix / p.CentroidY : p.Ix / (p.Height - p.CentroidY);
            double? StripK() => Curve(shape, down ? "Mx-" : "Mx", () => strips().BendingAboutX().Section, steel.E).Local?.CriticalStress / Plate(steel.E, bw, t);
            var klf = TableOrStrips(shape.FlexLocal is { } fl ? () => Nbr14762Members.LocalCoefficient(fl, bf / bw, d / bw) : null, StripK, "12");
            var ml = Nbr14762Members.LocalMoment(klf, bw, t, wc, steel.E);
            var cb = design.LateralBuckling?.Cb ?? 1.0;
            Func<string, SectionForces, double?>? at = null;
            if (hat is null)
                (lb, cb, mx, at) = GoverningSegment(flange, sagging, group, lb, cb, ml, wc, mDist);
            var me = hat is { } h
                ? Nbr14762Members.MonosymmetricLateralMoment(section, lb, lb, steel, h.J, h.ShearCenterAbove == !down)
                : Nbr14762Members.ElasticLateralMoment(global, lb, lb, steel, shape.Lateral, cb);
            var r = Nbr14762Members.Flexure(p.Wx, wc, ml, me, down ? mDistDown : mDist, steel, Math.Abs(mx.F.My));
            // 9.8.4 usa o M_Rd de 9.8.2.1 (início de escoamento da seção efetiva), sem FLT nem distorcional.
            var m0 = Nbr14762Members.Flexure(p.Wx, wc, ml, null, null, steel).Resistance;
            if (panel && sagging == upsideDown && hat is null)
            {
                // Mesa de baixo comprimida com a telha na de cima (sucção): Anexo F em vez de 9.8.2.2 e 9.8.2.3.
                var why = PanelOutOfRange(shape, steel, length);
                if (why is null)
                {
                    var rf = PanelFactor(shape);
                    var step = new CalcStep
                    {
                        Id = "nbr14762.flexao.x.painel",
                        Title = "Flexão em x com a telha na mesa tracionada (mesa de baixo comprimida)",
                        Formula = "M_Rd = R · W_ef · f_y / γ, com W_ef·f_y/γ de 9.8.2.1",
                        Symbols = [new("R", rf, "", "Tabela F.1, barra biapoiada"), new("W_ef·f_y/γ", m0, "kN·m", "início de escoamento da seção efetiva")],
                        Value = rf * m0,
                        Unit = "kN·m",
                        Norm = Nbr14762.Ref("Anexo F", "Tabela F.1"),
                        Comment = "Supõe as condições de montagem do anexo (telha de aço de 0,45 mm ou mais, parafusos a até 300 mm, traspasse ≥ 1,5·b_w, mesas travadas nos apoios). Não vale em balanço nem entre o ponto de inflexão e o apoio interno (F.4).",
                        Verdict = new TrailVerdict(Math.Abs(mx.F.My) <= rf * m0, Math.Abs(mx.F.My) / (rf * m0)),
                    };
                    r = new(step.Value, "Anexo F", step);
                    at = null;
                }
                else
                    notes.Add(new(CriteriaIssueKind.Note, "NBR14762_ANEXO_F_FORA", $"Telha na mesa de cima informada, mas o Anexo F não se aplica ({why}): a mesa de baixo comprimida fica com a FLT de 9.8.2.2.", Nbr14762.Ref("Anexo F")));
            }

            if (sagging)
                (mxRdPos, m0Pos, mxAtPos) = (r.Resistance, m0, at);
            else
                (mxRdNeg, m0Neg, mxAtNeg) = (r.Resistance, m0, at);
            if (hat is not null)
                add(down ? "nbr14762.flexao.x.negativo" : "nbr14762.flexao.x", down ? "Flexão em x (abas comprimidas)" : "Flexão em x (mesa comprimida)",
                    Nbr14762.Ref("9.8.2 e Anexo E"), mx, r.Trail);
            else if (single is null || (r.Trail.Verdict?.Utilization ?? 0) > (single.Value.Trail.Verdict?.Utilization ?? 0))
                single = (lb, r.Trail, mx);
        }

        // C_b por trecho destravado da mesa comprimida (9.8.2.2), pelo diagrama nos quartos do trecho, como no aço laminado:
        // vale o trecho e a combinação de maior M_Sd/M_Rd. Sem as posições dos travamentos ou sem os esforços nos quartos,
        // fica o maior L_b com C_b = 1 (ou o C_b informado), a favor da segurança.
        (double Lb, double Cb, (string C, SectionForces F) At, Func<string, SectionForces, double?>? RdAt) GoverningSegment(FlangeBracing? flange, bool sagging,
            List<(string Combination, SectionForces F)> group, double lbMax, double cbGiven, double ml, double wc, double? md)
        {
            var fallback = (lbMax, cbGiven, (group.MaxBy(a => Math.Abs(a.F.My)).Combination, group.MaxBy(a => Math.Abs(a.F.My)).F), (Func<string, SectionForces, double?>?)null);
            // L_b informado que cobre a barra toda é o trecho inteiro; menor, não se sabe onde ele está.
            if (forcesAt is null || flange?.UnbracedLength is { } given && Math.Abs(given - length) > 1e-9)
                return fallback;
            // Na peça, os trechos correm ao longo dela: contam os que cobrem a barra, e o C_b lê o diagrama das vizinhas.
            double Px(double x) => toPiece?.Invoke(x) ?? x;
            var start = 0.0;
            var segments = (flange ?? new FlangeBracing()).Segments(length).Select(l => (A: (start += l) - l, B: start, L: l)).ToList();
            var resistance = new Dictionary<(double, double), double>();
            double Rd(double l, double c) => resistance.TryGetValue((l, c), out var v) ? v
                : resistance[(l, c)] = Nbr14762Members.Flexure(p.Wx, wc, ml, Nbr14762Members.ElasticLateralMoment(global, l, l, steel, shape.Lateral, c), md, steel, null).Resistance;
            (double U, double Lb, double Cb, (string, SectionForces) At)? best = null;
            // Agrupado uma vez: o Where por combinação dentro do laço ficava quadrático no número de combinações.
            var byCombination = group.GroupBy(g => g.Combination).ToDictionary(g => g.Key, g => g.Select(x => x.F).ToList());
            // Pico do trecho e C_b de uma combinação.
            (SectionForces Peak, double Cb)? Segment(string c, double a, double b, double l)
            {
                SectionForces? peak = null;
                foreach (var f in byCombination.TryGetValue(c, out var list) ? list : [])
                    if (Px(f.X) >= a - 1e-9 && Px(f.X) <= b + 1e-9 && (peak is null || Math.Abs(f.My) > Math.Abs(peak.My)))
                        peak = f;
                if (peak is null)
                    return null;
                var cb = design.LateralBuckling?.Cb
                    ?? (forcesAt(c, a + 0.25 * l) is { } qa && forcesAt(c, a + 0.5 * l) is { } qb && forcesAt(c, a + 0.75 * l) is { } qc
                        ? Math.Min(3.0, Nbr8800Flexure.Cb(Math.Max(Math.Max(Math.Abs(qa.My), Math.Abs(qb.My)), Math.Max(Math.Abs(qc.My), Math.Abs(peak.My))), qa.My, qb.My, qc.My))
                        : 1.0);
                return (peak, cb);
            }
            foreach (var (a, b, l) in segments)
                foreach (var c in byCombination.Keys)
                {
                    if (Segment(c, a, b, l) is not { } sg)
                        continue;
                    var u = Math.Abs(sg.Peak.My) / Rd(l, sg.Cb);
                    if (best is null || u > best.Value.U)
                        best = (u, l, sg.Cb, (c, sg.Peak));
                }
            // Na flexão composta (9.9) cada combinação usa o M_Rd do seu trecho e do seu diagrama: o do trecho que governa a
            // flexão pura vinha de outra combinação, e com força axial o C_b dela podia ser o maior.
            var cache = new Dictionary<(string, int), double?>();
            // Seção no travamento: fica com o menor dos dois trechos (e o resultado não depende do sentido da barra).
            double? RdAt(string c, SectionForces f)
            {
                double? rd = null;
                for (var i = 0; i < segments.Count; i++)
                {
                    if (Px(f.X) < segments[i].A - 1e-9 || Px(f.X) > segments[i].B + 1e-9)
                        continue;
                    if (!cache.TryGetValue((c, i), out var v))
                        cache[(c, i)] = v = Segment(c, segments[i].A, segments[i].B, segments[i].L) is { } sg ? Rd(segments[i].L, sg.Cb) : null;
                    if (v is { } x && (rd is null || x < rd))
                        rd = x;
                }
                return rd;
            }
            return best is { } x ? (x.Lb, x.Cb, x.At, RdAt) : fallback;
        }

        // U e Z: um só registro de flexão em x, o sentido que governa.
        if (single is { } sx)
            add("nbr14762.flexao.x", "Flexão em x", Nbr14762.Ref("9.8.2"), sx.At, sx.Trail);

        double? MxRd(double my) => my >= 0 ? mxRdPos : mxRdNeg;
        if (shape.Hat is not null && all.Any(a => a.F.My != 0))
            notes.Add(new(CriteriaIssueKind.Note, "NBR14762_CARTOLA_ANEXO_E", "Cartola: M_e pelo Anexo E com C_m = 1,0 (a favor da segurança) e k_ℓ da flexão pelas faixas finitas (a Tabela 12 não tem a cartola).", Nbr14762.Ref("9.8.2.2 e Anexo E")));

        double? mzRd = null;
        if (all.Any(a => a.F.Mz != 0))
        {
            if (shape.MinorAxis)
                mzRd = MinorFlexure();
            else
                notes.Add(new(CriteriaIssueKind.Error, "NBR14762_FLEXAO_Y", $"Flexão em torno do eixo de menor inércia do {shape.Name} ainda não verificada pela fachada.", Nbr14762.Ref("9.8.2")));
        }

        var webFlat = bw - 2 * (t + shape.InnerRadius);
        var vx = Max(f => Math.Abs(f.Vz));
        double? vRd = null;
        if (vx.F.Vz != 0)
        {
            // Mais de uma alma (cartola): V_Rd é a soma das almas; a trilha mostra uma alma com a sua parte de V_Sd.
            var step = Nbr14762Members.Shear(webFlat, t, steel, shear: Math.Abs(vx.F.Vz) / shape.Webs);
            vRd = step.Value * shape.Webs;
            if (shape.Webs > 1)
                step.Comment = $"{shape.Webs} almas iguais: V_Sd e V_Rd por alma.";
            add("nbr14762.cortante", "Cortante na alma", Nbr14762.Ref("9.8.3"), vx, step);
        }

        // Força concentrada nas pontas (Anexo D): só com a terça apoiada pela mesa (c informado); a reação é o V_z da ponta.
        var own = memberLength ?? length;
        var tol = 1e-6 * own;
        var ends = all.Where(a => a.F.X <= tol || a.F.X >= own - tol).ToList();
        if (ends.Count > 0 && ends.Max(a => Math.Abs(a.F.Vz)) > 0)
        {
            if (bearing is { } c)
            {
                var kind = shape.Hat is not null ? Nbr14762Members.CripplingSection.Hat
                    : shape.Lateral == LateralBucklingShape.PointSymmetricZ ? (d > 0 ? Nbr14762Members.CripplingSection.LippedZee : Nbr14762Members.CripplingSection.Zee)
                    : d > 0 ? Nbr14762Members.CripplingSection.LippedChannel : Nbr14762Members.CripplingSection.Channel;
                // Cada ponta em cada combinação: apoio interno de barra contínua (reação dada, soma das cortantes dos dois
                // lados) pelos coeficientes de força interna; ponta livre pela reação da própria cortante.
                (CalcStep Step, (string Combination, SectionForces F) At)? worst = null;
                var interiorSeen = false;
                var unknownInterior = false;
                var peakMy = all.Max(a => Math.Abs(a.F.My));
                try
                {
                    foreach (var at in ends)
                    {
                        var atStart = at.F.X <= tol;
                        var reaction = interiorReaction?.Invoke(atStart, at.Combination);
                        interiorSeen |= reaction is not null;
                        // Ponta com momento e sem vizinha conhecida (transpasse, peça): apoio interno não identificado.
                        unknownInterior |= reaction is null && Math.Abs(at.F.My) > 0.05 * peakMy && Math.Abs(at.F.My) > 1e-6;
                        var f = reaction ?? Math.Abs(at.F.Vz);
                        if (f <= 0)
                            continue;
                        var step = Nbr14762Members.WebCrippling(kind, webFlat, t, shape.InnerRadius, c, steel, f / shape.Webs, reaction is not null);
                        if (worst is null || step.Verdict!.Utilization > worst.Value.Step.Verdict!.Utilization)
                            worst = (step, at);
                    }

                    if (worst is { } w)
                    {
                        if (shape.Webs > 1)
                            w.Step.Comment += $" {shape.Webs} almas: F_Sd e F_Rd por alma.";
                        add("nbr14762.enrugamento", "Força concentrada no apoio", Nbr14762.Ref("Anexo D"), w.At, w.Step);
                    }
                    notes.Add(unknownInterior
                        ? new(CriteriaIssueKind.Note, PendingChecks.ColdFormedInteriorCrippling, "Ponta com momento sem a barra vizinha alinhada (transpasse ou peça): o apoio interno não foi identificado e o enrugamento da alma ficou com a fórmula de extremidade; a força no apoio interno fica por conferir.", Nbr14762.Ref("Anexo D"))
                        : new(CriteriaIssueKind.Note, "NBR14762_ENRUGAMENTO_SO_PONTAS", interiorSeen
                            ? "Força concentrada verificada nos apoios, os internos pela força interna da Tabela com a reação dos dois lados; cargas concentradas no vão não são verificadas."
                            : "Força concentrada verificada só nos apoios de extremidade: cargas concentradas no vão não são verificadas.", Nbr14762.Ref("Anexo D")));
                }
                catch (ArgumentOutOfRangeException e)
                {
                    notes.Add(new(CriteriaIssueKind.Error, "NBR14762_ENRUGAMENTO_FORA", $"Força concentrada no apoio: {e.Message.Split(" (Parameter")[0]} Use enrijecedor ou apoio pela alma.", Nbr14762.Ref("Anexo D")));
                }
            }
            else
                notes.Add(new(CriteriaIssueKind.Note, "NBR14762_APOIO_PELA_ALMA", "Força concentrada nas pontas (Anexo D) não verificada: a barra é tomada como apoiada pela alma (cantoneira parafusada). Se apoiar pela mesa, informe o comprimento de apoio c no critério.", Nbr14762.Ref("Anexo D")));
        }

        // V_y (paralelo às mesas): a NBR 14762 só trata a alma, então cada mesa é tomada como alma pelas expressões de
        // 9.8.3. Mesa entre duas almas (cartola): k_v = 5 e só a mesa larga resiste (abas desprezadas). Mesa com uma borda
        // livre ou só com o enrijecedor de borda (U, Z): k_v = 1,2, como no cortante do eixo de menor inércia da AISC 360-22
        // (G6), a favor da segurança no U enrijecido; as duas mesas dividem V_y.
        var vy = Max(f => Math.Abs(f.Vy));
        if (vy.F.Vy != 0)
        {
            var between = shape.Hat is not null;
            var flanges = between ? 1 : 2;
            var flangeFlat = bf - (between || d > 0 ? 2 : 1) * (t + shape.InnerRadius);
            var step = Nbr14762Members.Shear(flangeFlat, t, steel, shear: Math.Abs(vy.F.Vy) / flanges, bucklingCoefficient: between ? 5.0 : 1.2);
            step.Id = "nbr14762.cortante.mesas";
            step.Title = "Força cortante resistente de cálculo nas mesas (V_y)";
            step.Comment = between
                ? "Mesa entre as duas almas tomada como alma (9.8.3, k_v = 5); abas desprezadas."
                : "Cada mesa tomada como alma (9.8.3) com k_v = 1,2 (borda livre, AISC 360-22 G6); V_Sd e V_Rd por mesa.";
            add("nbr14762.cortante.mesas", "Cortante nas mesas", Nbr14762.Ref("9.8.3"), vy, step);
        }

        // Momento com cortante (9.8.4) e flexão composta (9.9): o maior valor entre as seções.
        // A trilha é montada só para o pior: são centenas de milhares de seções num galpão com ponte rolante.
        double? worstMv = null, worstNm = null;
        (string C, SectionForces F) atMv = (string.Empty, default!), atNm = (string.Empty, default!);
        CalcStep MomentShear(SectionForces f) => Nbr14762Members.MomentShear(Math.Abs(f.My), (f.My >= 0 ? m0Pos : m0Neg)!.Value, Math.Abs(f.Vz), vRd!.Value);
        double? AxialRd(SectionForces f) => f.N == 0 ? 1.0 : f.N > 0 ? (End(f.X) ? nt : nt0) : nc;
        double? MajorRd(string c, SectionForces f) => f.My == 0 ? 1.0 : (f.My >= 0 ? mxAtPos : mxAtNeg)?.Invoke(c, f) ?? MxRd(f.My);
        foreach (var (c, f) in all)
        {
            if ((f.My >= 0 ? m0Pos : m0Neg) is { } mr && vRd is { } vr && f.My != 0 && f.Vz != 0)
            {
                Nbr8800.Positive(mr, vr);
                var (m, v) = (Math.Abs(f.My) / mr, Math.Abs(f.Vz) / vr);
                var value = m * m + v * v;
                if (worstMv is null || value > worstMv.Value)
                    (worstMv, atMv) = (value, (c, f));
            }

            // 9.9 com M_x e M_y; sem força axial, vale para a flexão oblíqua.
            var nRd = AxialRd(f);
            var mxr = MajorRd(c, f);
            var mzr = f.Mz == 0 ? (double?)null : mzRd;
            var bending = (f.My != 0 ? 1 : 0) + (f.Mz != 0 ? 1 : 0);
            if (nRd is { } nr && mxr is { } mr2 && (f.Mz == 0 || mzr is not null) && (f.N != 0 ? bending >= 1 : bending == 2))
            {
                var value = Nbr14762Members.CombinedValue(f.N, nr, f.My, mr2, f.Mz, mzr);
                if (worstNm is null || value > worstNm.Value)
                    (worstNm, atNm) = (value, (c, f));
            }
        }

        if (worstMv is not null)
            add("nbr14762.momento-cortante", "Momento e cortante", Nbr14762.Ref("9.8.4"), atMv, MomentShear(atMv.F));
        if (worstNm is not null)
            add("nbr14762.interacao", "Força axial e flexão", Nbr14762.Ref("9.9"), atNm,
                Nbr14762Members.Combined(atNm.F.N, AxialRd(atNm.F)!.Value, atNm.F.My, MajorRd(atNm.C, atNm.F)!.Value, atNm.F.Mz, atNm.F.Mz == 0 ? null : mzRd));
        // M_z (9.8.2 em torno do eixo vertical): o sinal do M_z local não diz de que lado do perfil é a compressão sem a
        // orientação da seção na barra; os dois sentidos são calculados e vale o menor M_Rd, a favor da segurança. M_ℓ e
        // M_dist das faixas finitas sob essa flexão; M_e do Anexo E no U (eixo vertical perpendicular ao de simetria) e de
        // 9.8.2.2 com os eixos trocados na cartola (fletida em torno do eixo de simetria).
        double? MinorFlexure()
        {
            var mz = Max(f => Math.Abs(f.Mz));
            var lx = (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length);
            var swapped = section with { Ix = section.Iy, Iy = section.Ix };
            var scRight = (p.ShearCenterX ?? p.CentroidX) > p.CentroidX;
            (double Rd, CalcStep Trail)? worst = null;
            foreach (var right in new[] { true, false })
            {
                var (bent, wcStrip) = shape.Strips().BendingAboutZ(right);
                var sig = Curve(shape, right ? "Mz+" : "Mz-", () => bent, steel.E);
                if (sig.Local is not { } local)
                {
                    notes.Add(new(CriteriaIssueKind.Error, "NBR14762_FLEXAO_Y", $"M_z no {shape.Name}: as faixas finitas não dão mínimo local para M_ℓ; flexão em torno do eixo de menor inércia não verificada.", Nbr14762.Ref("9.8.2.1")));
                    return null;
                }

                var wc = right ? p.Iy / (p.Width - p.CentroidX) : p.Iy / p.CentroidX;
                // Z: sem FLT em M_z. Fletida em torno do eixo de menor inércia a barra não flamba lateralmente (9.8.2.2 não
                // dá M_e para esse caso), como na flexão em y das seções I.
                double? me = shape.MinorJ is { } jz
                    ? Nbr14762Members.MonosymmetricLateralMoment(new CompressionSection(p.Area, p.Iy, p.Ix, p.J, p.Cw ?? 0, SectionSymmetry.MonoY, Y0: section.X0), lx, BucklingLengths.Torsion(design, length), steel, jz, right == scRight)
                    : shape.Lateral == LateralBucklingShape.PointSymmetricZ ? null
                    : Nbr14762Members.ElasticLateralMoment(swapped, lx, BucklingLengths.Torsion(design, length), steel, LateralBucklingShape.Symmetric);
                double? dist = shape.D > 0 && !shape.Closed && sig.Distortional is { } dm ? dm.CriticalStress * wcStrip : null;
                var r = Nbr14762Members.Flexure(p.Wy, wc, local.CriticalStress * wcStrip, me, dist, steel, Math.Abs(mz.F.Mz));
                if (worst is null || r.Resistance < worst.Value.Rd)
                    worst = (r.Resistance, r.Trail);
            }

            worst!.Value.Trail.Comment = "Flexão em torno do eixo vertical: o menor M_Rd entre os dois sentidos (compressão na alma ou nas pontas das mesas).";
            add("nbr14762.flexao.y", "Flexão em y", Nbr14762.Ref("9.8.2"), mz, worst.Value.Trail);
            return worst.Value.Rd;
        }

        // k_ℓ pela tabela ou, fora dos intervalos dela, pela análise de estabilidade elástica que a norma admite
        // (faixas finitas): k_ℓ = σ_ℓ/[π²·E/(12·(1 − ν²)·(b_w/t)²)], com σ_ℓ no primeiro mínimo da curva de assinatura.
        // Sem caso na tabela (table nulo), direto pelas faixas.
        double TableOrStrips(Func<double>? table, Func<double?> strips, string number)
        {
            try
            {
                if (table is not null)
                    return table();
            }
            catch (ArgumentOutOfRangeException)
            {
                if (strips() is not { } k0 || double.IsNaN(k0))
                    throw;
                notes.Add(new(CriteriaIssueKind.Note, $"NBR14762_KL_FAIXAS_{number}", $"Proporções fora da Tabela {number}: k_ℓ pelas faixas finitas (mínimo local da curva de assinatura), {k0:0.00}.", Nbr14762.Ref("9.7.2 e 9.8.2.1")));
                return k0;
            }

            return strips() is { } k && !double.IsNaN(k) ? k : throw new ArgumentOutOfRangeException(nameof(strips), $"Sem mínimo local nas faixas finitas para o k_ℓ da Tabela {number}.");
        }

        notes.Add(new(CriteriaIssueKind.Note, "NBR14762_KL_NOMINAL", "k_ℓ das Tabelas 9 e 12 com as cotas nominais do catálogo (b_w, b_f e D).", Nbr14762.Ref("9.7.2")));
    }

    /// <summary>π²·E/(12·(1 − ν²)·(b_w/t)²), a tensão de flambagem da alma com k = 1 (9.7.2 e 9.8.2.1).</summary>
    private static double Plate(double e, double bw, double t) => Math.PI * Math.PI * e / (12 * (1 - 0.09) * Math.Pow(bw / t, 2));

    /// <summary>Fator R da Tabela F.1 para a barra biapoiada (o das contínuas não cobre o vão entre inflexão e apoio, F.4).</summary>
    private static double PanelFactor(Shape shape)
    {
        var bw = shape.Bw * 1000;
        var zee = shape.Lateral == LateralBucklingShape.PointSymmetricZ;
        return bw <= 165 ? 0.70 : bw <= 216 ? 0.65 : zee ? 0.50 : 0.40;
    }

    /// <summary>Condições de geometria e material do Anexo F (a, b, c, d, e, g, m); nulo quando todas valem.</summary>
    private static string? PanelOutOfRange(Shape shape, SteelGrade steel, double length)
    {
        var (bw, bf, t) = (shape.Bw, shape.Bf, shape.T);
        var flat = bf - 2 * (shape.InnerRadius + t);
        return shape.D <= 0 ? "mesa sem enrijecedor de borda"
            : bw > 0.292 + 1e-9 ? "b_w acima de 292 mm"
            : bw / t is < 60 or > 170 ? $"b_w/t = {bw / t:0.#} fora de 60 a 170"
            : bw / bf is < 2.8 or > 4.5 ? $"b_w/b_f = {bw / bf:0.##} fora de 2,8 a 4,5"
            : flat / t is < 16 or > 43 ? $"b/t da mesa = {flat / t:0.#} fora de 16 a 43"
            : length >= 10 ? "vão de 10 m ou mais"
            : steel.Fy > 410e3 + 1e-6 ? "f_y acima de 410 MPa"
            : null;
    }
}
