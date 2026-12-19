using System.Collections.Concurrent;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Nbr;
using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Parte da fachada para perfis formados a frio pela NBR 14762:2010 (roteiro 4.1a). Primeira parte: U enrijecido de
/// catálogo, em pé, pelo método da seção efetiva. Tração (9.6), compressão com a distorcional (9.7), flexão em x
/// (9.8.2), cortante (9.8.3), momento com cortante (9.8.4) e flexão composta (9.9). N_dist e M_dist saem das faixas
/// finitas (ADR 0054), guardadas por perfil; k_ℓ sai das Tabelas 9 e 12.
/// </summary>
internal static class ColdFormedMemberDesigner
{
    private static readonly ConcurrentDictionary<string, (double? NDist, double? MDist)> StripCache = new();

    /// <summary>Faixa de meias ondas da curva de assinatura (m).</summary>
    private const double MinHalfWave = 0.02, MaxHalfWave = 3.0;

    internal delegate void AddCheck(string id, string title, NormReference reference, (string C, SectionForces F) at, CalcStep trail);

    internal static void Check(
        ColdFormedLippedChannelSection ue,
        SectionProperties p,
        SteelGrade steel,
        MemberDesign design,
        double length,
        IReadOnlyList<(string Combination, SectionForces F)> all,
        AddCheck add,
        List<CriteriaIssue> notes)
    {
        (string C, SectionForces F) Max(Func<SectionForces, double> pick) => all.MaxBy(t => pick(t.F));
        var (bw, bf, d, t) = (ue.Bw, ue.Bf, ue.D, ue.T);
        // Eixo x (horizontal) é o de simetria do U em pé; o centro de cisalhamento fica do lado da alma.
        var section = new CompressionSection(p.Area, p.Ix, p.Iy, p.J, p.Cw ?? 0, SectionSymmetry.MonoX,
            X0: (p.ShearCenterX ?? p.CentroidX) - p.CentroidX);
        var key = $"{ue.Name}|{bw}|{bf}|{d}|{t}";
        var (nDist, mDist) = StripCache.GetOrAdd(key, _ =>
        {
            var strips = StripSection.LippedChannel(bw - t, bf - t, d - t / 2, t);
            var n = FiniteStrip.DistortionalForce(strips, MinHalfWave, MaxHalfWave, steel.E).Value;
            var m = FiniteStrip.BendingMoments(strips, MinHalfWave, MaxHalfWave, steel.E).Value;
            return (double.IsNaN(n) ? null : n, double.IsNaN(m) ? null : m);
        });

        var tension = Max(f => f.N);
        var compression = Max(f => -f.N);
        double? nt = null, nc = null;
        if (tension.F.N > 0)
        {
            // shortcut: área líquida = bruta e C_t = 1 (sem furos), até a barra guardar as ligações das pontas.
            var step = Nbr14762Members.Tension(p.Area, p.Area, p.Area, 1.0, steel, tension.F.N);
            nt = step.Value;
            add("nbr14762.tracao", "Tração", Nbr14762.Ref("9.6"), tension, step);
            add("nbr14762.esbeltez.tracao", "Esbeltez da barra tracionada", Nbr14762.Ref("9.6"), tension,
                Nbr14762.TensionSlenderness(length, Math.Sqrt(Math.Min(p.Ix, p.Iy) / p.Area)));
        }

        if (compression.F.N < 0 && !design.SkipBuckling)
        {
            var kl = Nbr14762.LocalCoefficient(LocalBucklingCase.LippedChannelZOrHat, bf / bw, d / bw);
            var lengths = new UnbracedLengths(
                (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length),
                (design.BucklingZ ?? new BucklingAxis()).EffectiveLength(length),
                length);
            var r = Nbr14762.Compression(section, lengths, steel, axialForce: -compression.F.N, mse: new EffectiveSectionData(kl, bw, t));
            nc = r.Resistance;
            add("nbr14762.compressao", "Compressão", Nbr14762.Ref("9.7.2"), compression, r.Trail);
            if (nDist is { } nd)
            {
                var dist = Nbr14762.Distortional(p.Area, nd, steel, -compression.F.N);
                nc = Math.Min(nc.Value, dist.Value);
                add("nbr14762.distorcional", "Compressão: distorcional", Nbr14762.Ref("9.7.3"), compression, dist);
            }
        }

        var mx = Max(f => Math.Abs(f.My));
        double? mxRd = null;
        if (mx.F.My != 0)
        {
            var lb = new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }
                .Select(f => (f ?? new FlangeBracing()).Segments(length).Max()).Max();
            var klf = Nbr14762Members.LocalCoefficient(FlexuralLocalCase.LippedChannelOrZ, bf / bw, d / bw);
            var ml = Nbr14762Members.LocalMoment(klf, bw, t, p.Wx, steel.E);
            var me = Nbr14762Members.ElasticLateralMoment(section, lb, lb, steel, LateralBucklingShape.Symmetric, design.LateralBuckling?.Cb ?? 1.0);
            var r = Nbr14762Members.Flexure(p.Wx, p.Wx, ml, me, mDist, steel, Math.Abs(mx.F.My));
            mxRd = r.Resistance;
            add("nbr14762.flexao.x", "Flexão em x", Nbr14762.Ref("9.8.2"), mx, r.Trail);
        }

        if (all.Any(a => a.F.Mz != 0))
            notes.Add(new(CriteriaIssueKind.Error, "NBR14762_FLEXAO_Y", "Flexão em torno do eixo de menor inércia do U enrijecido ainda não verificada pela fachada.", Nbr14762.Ref("9.8.2")));

        var webFlat = bw - 2 * (t + ue.InnerRadius);
        var vx = Max(f => Math.Abs(f.Vz));
        double? vRd = null;
        if (vx.F.Vz != 0)
        {
            var step = Nbr14762Members.Shear(webFlat, t, steel, shear: Math.Abs(vx.F.Vz));
            vRd = step.Value;
            add("nbr14762.cortante", "Cortante na alma", Nbr14762.Ref("9.8.3"), vx, step);
        }

        if (all.Any(a => a.F.Vy != 0))
            notes.Add(new(CriteriaIssueKind.Error, "NBR14762_CORTANTE_Y", "Cortante nas mesas do U enrijecido ainda não verificado pela fachada.", Nbr14762.Ref("9.8.3")));

        // Momento com cortante (9.8.4) e flexão composta (9.9): o maior valor entre as seções.
        CalcStep? worstMv = null, worstNm = null;
        (string C, SectionForces F) atMv = default, atNm = default;
        foreach (var (c, f) in all)
        {
            if (mxRd is { } mr && vRd is { } vr && f.My != 0 && f.Vz != 0)
            {
                var s = Nbr14762Members.MomentShear(Math.Abs(f.My), mr, Math.Abs(f.Vz), vr);
                if (worstMv is null || s.Value > worstMv.Value)
                    (worstMv, atMv) = (s, (c, f));
            }

            var nRd = f.N >= 0 ? nt : nc;
            if (mxRd is { } mr2 && nRd is { } nr && f.N != 0 && f.My != 0)
            {
                var s = Nbr14762Members.Combined(f.N, nr, f.My, mr2);
                if (worstNm is null || s.Value > worstNm.Value)
                    (worstNm, atNm) = (s, (c, f));
            }
        }

        if (worstMv is not null)
            add("nbr14762.momento-cortante", "Momento e cortante", Nbr14762.Ref("9.8.4"), atMv, worstMv);
        if (worstNm is not null)
            add("nbr14762.interacao", "Força axial e flexão", Nbr14762.Ref("9.9"), atNm, worstNm);
        notes.Add(new(CriteriaIssueKind.Note, "NBR14762_KL_NOMINAL", "k_ℓ das Tabelas 9 e 12 com as cotas nominais do catálogo (b_w, b_f e D).", Nbr14762.Ref("9.7.2")));
    }
}
