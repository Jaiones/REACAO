using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Carga no vão de barra em U, U enrijecido ou cartola fora do centro de torção. O modelo leva a carga pelo eixo da barra
/// (centroide), sem o torque da excentricidade, e a verificação só soma o empenamento quando a barra tem torque; sem ele,
/// fica a pendência com o tamanho do efeito: σ_w/σ_b para carga uniforme com apoios em garfo (Vlasov; Seaburg e Carter,
/// AISC Design Guide 9, 1997, apêndice B, caso 3), B = m·(1 − sech(λL/2))/λ² no meio do vão, σ_w = B·W_n/C_w e σ_b = M/W.
/// </summary>
internal static class ShearCenterLoad
{
    /// <summary>
    /// Excentricidade (m) e σ_w/σ_b da carga uniforme no vão; nulo fora do U, U enrijecido e cartola. Web é verdadeiro no U
    /// (carga na alma) e falso na cartola (carga lateral pelo centroide).
    /// </summary>
    public static (double Eccentricity, double Ratio, bool Web)? Effect(CatalogProfile profile, double length, SteelGrade steel)
    {
        var p = profile.Properties;
        if (!(p.Cw is > 0 and var cw) || !(p.J > 0) || !(length > 0))
            return null;
        (double e, double wn, double w, bool web)? g = profile.Section switch
        {
            // U laminado: e do centro de torção à linha média da alma e W_n = h_o·máx(b − e, e)/2 (AISC Design Guide 9, apêndice C).
            TaperedChannelSection u when u.Bf - u.Tw / 2 is var ub && u.D - u.Tf is var uh && 3 * ub * ub * u.Tf / (6 * ub * u.Tf + uh * u.Tw) is var ue
                => (ue, uh / 2 * Math.Max(ub - ue, ue), p.Wx, true),
            // Formado a frio: alma à esquerda, linha média em x = t/2.
            ColdFormedChannelSection or ColdFormedLippedChannelSection when p.ShearCenterX is { } sx && profile.Section is ColdFormedSectionBase c
                => (Math.Abs(sx - c.T / 2), c.NormalizedWarping, p.Wx, true),
            ColdFormedHatSection or ColdFormedTrapezoidalHatSection when p.ShearCenterY is { } sy && profile.Section is ColdFormedSectionBase c
                => (Math.Abs(sy - p.CentroidY), c.NormalizedWarping, p.Wy, false),
            _ => null,
        };
        if (g is not var (e, wn, w, isWeb) || !(e > 1e-6) || !(w > 0))
            return null;
        var lambda = Math.Sqrt(steel.G * p.J / (steel.E * cw));
        var bimoment = e * (1 - 1 / Math.Cosh(lambda * length / 2)) / (lambda * lambda); // por kN/m de carga
        return (e, bimoment * wn / cw / (length * length / 8 / w), isWeb);
    }

    /// <summary>Pendência da barra, ou nulo quando não há carga no vão que gire a seção.</summary>
    public static CriteriaIssue? Note(StructuralModel model, Member m, CatalogProfile profile, SteelGrade steel, bool coldFormed)
    {
        var design = model.EffectiveDesign(m);
        if (m.Section.Profile?.Arrangement is not null || design.Role is MemberRole.Purlin or MemberRole.Tie
            || model.EffectiveDesignOptions(m).TryGetValue(TorsionKeys.Restrained, out var r) && bool.TryParse(r, out var on) && on
            || Effect(profile, m.Length, steel) is not var (e, ratio, web))
            return null;
        // Direção que gira a seção: no U, a do plano da alma (eixo y do perfil); na cartola, a lateral (eixo x). Em pé, o x do
        // perfil fica no y local e o y do perfil no z local; deitado, o contrário.
        var p = profile.Properties;
        var standing = m.Section.AxisOnLocalY is { } axis ? axis == SectionAxis.X : Math.Abs(m.Section.InertiaY - p.Ix) <= Math.Abs(m.Section.InertiaY - p.Iy);
        var local = web == standing ? 2 : 1;
        var axes = m.LocalAxes();
        double Along(LoadDirection d) => d switch
        {
            LoadDirection.LocalX => 0,
            LoadDirection.LocalY => local == 1 ? 1 : 0,
            LoadDirection.LocalZ => local == 2 ? 1 : 0,
            LoadDirection.GlobalX => axes[local, 0],
            LoadDirection.GlobalY => axes[local, 1],
            _ => axes[local, 2],
        };
        bool Turns(LoadDirection d, double value) => Math.Abs(Along(d) * value) > 1e-9;
        var cases = model.LoadCases;
        // Torque lançado pelo usuário (momento em torno do x local): a verificação já soma o empenamento.
        if (cases.Any(c => c.DistributedMoments.Any(l => l.Member.Id == m.Id && l.Direction == LoadDirection.LocalX)
                || c.PointMoments.Any(l => l.Member.Id == m.Id && l.Direction == LoadDirection.LocalX)))
            return null;
        if (!cases.Any(c => c.UniformLoads.Any(l => l.Member.Id == m.Id && Turns(l.Direction, l.Value))
                || c.DistributedLoads.Any(l => l.Member.Id == m.Id && Turns(l.Direction, Math.Abs(l.StartValue) + Math.Abs(l.EndValue)))
                || c.PointLoads.Any(l => l.Member.Id == m.Id && Turns(l.Direction, l.Value))))
            return null;
        var where = web ? "da linha média da alma" : "do centroide";
        var load = web ? "na alma" : "lateral pelo centroide";
        return new CriteriaIssue(CriteriaIssueKind.Note, PendingChecks.ShearCenterLoad,
            $"Carga no vão fora do centro de torção: nesta seção ele fica a {e * 1000:0.#} mm {where}, e o cálculo leva a carga pelo eixo da barra, sem o torque. "
            + $"Com carga uniforme {load} e apoios em garfo, o empenamento chega a {ratio:0.00} vez a tensão da flexão neste vão (Vlasov), e não entra na verificação. "
            + $"Trave a barra contra o giro (laje, telha ou travamentos) e marque \"Travada contra o giro\" nos critérios, ou lance o torque, carga vezes {e * 1000:0.#} mm, como momento em torno do eixo x local.",
            coldFormed ? Nbr14762.Ref("9.8.2.2") : Nbr8800.Ref("5.5.2.3"));
    }
}
