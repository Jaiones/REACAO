using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Seismic;
using Reacao.Core.Model;
using CodeSteelGrade = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Sorteio de propriedades das contas mistas e do sismo, como o da verificação de aço (<see cref="DesignPropertyTests"/>).
/// Nenhuma conta aqui tira número de livro. As propriedades valem por qualquer leitura da norma:
/// <list type="bullet">
/// <item>Viga mista (NBR 8800:2024, Anexo L): mais conectores, f_ck, laje mais grossa ou aço mais forte nunca baixam o
/// M_Rd; ele nunca fica abaixo do perfil de aço sozinho (M_pl/γ_a1 com a viga contida pela laje) nem acima da interação
/// completa.</item>
/// <item>Pilar misto (Anexo M): mais f_ck, f_y ou parede nunca baixam o N_Rd, mais comprimento nunca o sobe, o
/// aproveitamento cresce com a força e com os momentos, e o tubo circular não muda ao trocar os eixos.</item>
/// <item>Laje mista (Anexo N): mais espessura, f_y ou f_ck nunca baixam a resistência; mais vão de cisalhamento nunca
/// sobe o cisalhamento longitudinal (m-k).</item>
/// <item>Sismo (NBR 15421:2023, 9.1 e 9.3): C_s cresce com a aceleração e a importância, cai com o R e o período, nunca
/// abaixo de 0,01; as forças somam H = C_s·W, são positivas e H é proporcional a W.</item>
/// </list>
/// </summary>
public class CompositeAndSeismicPropertyTests
{
    private const double Rel = 1e-9;

    private static double U(Random r, double a, double b) => a + (b - a) * r.NextDouble();

    private static double Ec(double fck) => 5600e3 * Math.Sqrt(fck / 1000); // NBR 6118:2023, 8.2.8 (granito), kN/m²

    // I soldados duplamente simétricos e compactos para a alma (h/t_w ≤ 3,76·√(E/f_y) com f_y até 450 MPa).
    private static ISection Weld(double d, double bf, double tf, double tw)
    {
        var h = d - 2 * tf;
        var area = 2 * bf * tf + h * tw;
        var ix = (bf * d * d * d - (bf - tw) * h * h * h) / 12;
        var iy = 2 * tf * bf * bf * bf / 12 + h * tw * tw * tw / 12;
        var zx = bf * tf * (d - tf) + tw * h * h / 4;
        var j = (2 * bf * tf * tf * tf + h * tw * tw * tw) / 3;
        return new ISection(d, bf, tf, tw, h, area, ix, iy, j, ix / (d / 2), zx, Welded: true);
    }

    private static CompositeBeam RandomBeam(Random r)
    {
        var d = U(r, 0.25, 0.60);
        var steel = Weld(d, U(r, 0.12, 0.25), U(r, 0.008, 0.019), U(r, Math.Max(0.0063, d / 85), 0.0125));
        var fck = U(r, 20e3, 50e3);
        var deck = r.Next(3) == 0;
        var slab = deck ? new CompositeSlab(U(r, 0.05, 0.10), fck, Ec(fck), 0.075, SlabKind.DeckPerpendicular) : new CompositeSlab(U(r, 0.08, 0.16), fck, Ec(fck));
        return new CompositeBeam(steel, new CodeSteelGrade(U(r, 250e3, 350e3), 450e3), slab, U(r, 5, 12), U(r, 1, 3), U(r, 1, 3),
            new StudConnector(r.Next(2) == 0 ? 0.0159 : 0.019, 415e3), r.Next(4, 60), r.Next(2) == 0);
    }

    [Fact]
    public void Viga_mista_sorteada()
    {
        var r = new Random(20261228);
        var bad = new List<string>();
        var count = 0;
        for (var i = 0; i < 400; i++)
        {
            var b = RandomBeam(r);
            CompositeBeamResult a;
            try
            {
                a = Nbr8800CompositeBeam.Resistance(b);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                continue; // dados fora do que o Anexo L cobre (recusa com o motivo)
            }

            count++;
            var tag = $"#{i} d={b.Steel.D:0.###} tc={b.Slab.Thickness:0.###} fck={b.Slab.Fck / 1000:0} n={b.StudsPerHalfSpan} {b.Slab.Kind}";
            var steelAlone = b.Steel.Zx * b.Grade.Fy / Nbr8800.GammaA1;
            if (!(a.Resistance > 0) || !double.IsFinite(a.Resistance))
                bad.Add($"{tag}: M_Rd = {a.Resistance}");
            if (a.Interaction is <= 0 or > 1 + Rel)
                bad.Add($"{tag}: grau de interação {a.Interaction}");
            if (a.InteractionOk && a.Resistance < steelAlone * (1 - 1e-6))
                bad.Add($"{tag}: M_Rd {a.Resistance:0.#} abaixo do perfil sozinho {steelAlone:0.#}");

            void NotLess(string what, CompositeBeam more)
            {
                CompositeBeamResult m;
                try
                {
                    m = Nbr8800CompositeBeam.Resistance(more);
                }
                catch (Exception e) when (e is ArgumentException or NotSupportedException)
                {
                    return;
                }

                if (m.Resistance < a.Resistance * (1 - 1e-6))
                    bad.Add($"{tag}: {what} baixou o M_Rd de {a.Resistance:0.#} para {m.Resistance:0.#}");
            }

            NotLess("mais conectores", b with { StudsPerHalfSpan = b.StudsPerHalfSpan + 10 });
            NotLess("f_ck maior", b with { Slab = b.Slab with { Fck = b.Slab.Fck + 10e3, Ec = Ec(b.Slab.Fck + 10e3) } });
            NotLess("laje mais grossa", b with { Slab = b.Slab with { Thickness = b.Slab.Thickness + 0.02 } });
            NotLess("aço mais forte", b with { Grade = new CodeSteelGrade(b.Grade.Fy + 50e3, 450e3) });
            NotLess("interação completa", b with { StudsPerHalfSpan = 1000 });

            var mFull = Nbr8800CompositeBeam.Resistance(b with { StudsPerHalfSpan = 1000 }).Resistance;
            if (a.Resistance > mFull * (1 + 1e-6))
                bad.Add($"{tag}: M_Rd {a.Resistance:0.#} acima da interação completa {mFull:0.#}");

            // O aproveitamento cresce com o momento.
            var m1 = Nbr8800CompositeBeam.Resistance(b, 0.5 * a.Resistance).Trail.Verdict!.Utilization;
            var m2 = Nbr8800CompositeBeam.Resistance(b, 0.8 * a.Resistance).Trail.Verdict!.Utilization;
            if (m2 < m1 - Rel)
                bad.Add($"{tag}: mais momento deu aproveitamento menor ({m1:0.###} → {m2:0.###})");
        }

        Assert.True(count > 300, $"só {count} vigas calculadas");
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(30)));
    }

    private static FilledTube Tube(bool circular, double h, double w, double t, double fck)
    {
        if (circular)
        {
            var d = h - 2 * t;
            var i = Math.PI * (Math.Pow(h, 4) - Math.Pow(d, 4)) / 64;
            var z = (h * h * h - d * d * d) / 6;
            return new FilledTube(true, h, h, t, 0, Math.PI * (h * h - d * d) / 4, i, i, z, z, fck, Ec(fck));
        }

        var (hi, wi) = (h - 2 * t, w - 2 * t);
        return new FilledTube(false, h, w, t, 2 * t, h * w - hi * wi, (w * h * h * h - wi * hi * hi * hi) / 12, (h * w * w * w - hi * wi * wi * wi) / 12,
            (w * h * h - wi * hi * hi) / 4, (h * w * w - hi * wi * wi) / 4, fck, Ec(fck));
    }

    [Fact]
    public void Pilar_misto_sorteado()
    {
        var r = new Random(20261229);
        var bad = new List<string>();
        var count = 0;
        for (var i = 0; i < 400; i++)
        {
            var circular = r.Next(2) == 0;
            var h = U(r, 0.15, 0.50);
            var w = circular ? h : U(r, 0.15, 0.50);
            var t = U(r, Math.Max(h, w) / 45, Math.Max(h, w) / 20);
            var fck = U(r, 20e3, 50e3);
            var c = Tube(circular, h, w, t, fck);
            var g = new CodeSteelGrade(U(r, 250e3, 350e3), 450e3);
            var (lx, ly) = (U(r, 2, 8), U(r, 2, 8));
            double Nrd(FilledTube tube, CodeSteelGrade grade, double x, double y) => Nbr8800CompositeColumn.Axial(tube, grade, x, y).Value;
            double nrd;
            try
            {
                nrd = Nrd(c, g, lx, ly);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                continue; // parede esbelta para o Anexo M (recusa com o motivo)
            }

            count++;
            var tag = $"#{i} {(circular ? "Ø" : "□")} {h:0.###}x{w:0.###}x{t * 1000:0.#} fck={fck / 1000:0} L={lx:0.#}/{ly:0.#}";
            void Check(string what, Func<double> more, bool up)
            {
                double v;
                try
                {
                    v = more();
                }
                catch (Exception e) when (e is ArgumentException or NotSupportedException)
                {
                    return;
                }

                if (up ? v < nrd * (1 - 1e-9) : v > nrd * (1 + 1e-9))
                    bad.Add($"{tag}: {what} levou o N_Rd de {nrd:0.#} para {v:0.#}");
            }

            Check("f_ck maior", () => Nrd(c with { Fck = fck + 10e3, Ec = Ec(fck + 10e3) }, g, lx, ly), true);
            Check("aço mais forte", () => Nrd(c, new CodeSteelGrade(g.Fy + 50e3, 450e3), lx, ly), true);
            Check("parede mais grossa", () => Nrd(Tube(circular, h, w, t * 1.2, fck), g, lx, ly), true);
            Check("barra mais longa", () => Nrd(c, g, lx * 1.3, ly * 1.3), false);
            if (circular && Math.Abs(Nrd(c, g, ly, lx) - nrd) > Rel * nrd)
                bad.Add($"{tag}: trocar os eixos do tubo circular mudou o N_Rd");

            var (mx, my) = (U(r, 0, 0.3) * Nbr8800CompositeColumn.PlasticMoment(c, g, true), U(r, 0, 0.3) * Nbr8800CompositeColumn.PlasticMoment(c, g, false));
            double Ut(double n, double x, double y) => Nbr8800CompositeColumn.Interaction(c, g, lx, ly, n, x, y).Verdict!.Utilization;
            var n0 = U(r, 0.1, 0.6) * nrd;
            var u0 = Ut(n0, mx, my);
            if (Ut(n0 * 1.2, mx, my) < u0 - Rel)
                bad.Add($"{tag}: mais força deu aproveitamento menor");
            if (Ut(n0, mx * 1.2 + 1, my) < u0 - Rel || Ut(n0, mx, my * 1.2 + 1) < u0 - Rel)
                bad.Add($"{tag}: mais momento deu aproveitamento menor");
            if (Math.Abs(Ut(n0, -mx, -my) - u0) > Rel)
                bad.Add($"{tag}: o sinal do momento mudou o aproveitamento");
        }

        Assert.True(count > 300, $"só {count} pilares calculados");
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(30)));
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Run(CatalogProfile profile, Material material, double length, bool column, IReadOnlyDictionary<string, string> options, SectionForces[] stations)
    {
        var model = new StructuralModel();
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), column ? model.AddNode(2, 0, 0, length) : model.AddNode(2, length, 0, 0), profile.ToCoreSection(), material)
        {
            Design = new MemberDesign
            {
                Role = column ? MemberRole.Column : MemberRole.Beam,
                LateralBuckling = new() { Top = new() { UnbracedLength = length }, Bottom = new() { UnbracedLength = length } },
            },
            Criterion = new CriterionLink(column ? "pilar misto" : "viga mista") { Options = options },
        });
        return Assert.Single(new SteelMemberDesigner().Check(model, new Forces(stations)));
    }

    private static Dictionary<string, double> Max(MemberCheckResult r) =>
        r.Checks.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.Max(c => c.Utilization));

    /// <summary>
    /// Viga e pilar mistos pela fachada da verificação, com os critérios sorteados: mais carga nunca melhora uma
    /// verificação, a barra espelhada (x → L − x) dá o mesmo resultado, e barra que atende tem a verificação mista.
    /// </summary>
    [Fact]
    public void Viga_e_pilar_mistos_pela_verificacao_sorteados()
    {
        var r = new Random(20261232);
        var beams = ProfileCatalogs.Gerdau.Profiles.Where(p => p.Shape == ProfileShape.ParallelFlangeI && p.Properties.Ix > 5000e-8).ToList();
        var tubes = ProfileCatalogs.All.SelectMany(c => c.Profiles).Where(p => p.Shape is ProfileShape.CircularTube or ProfileShape.RectangularTube && p.Properties.Area > 8e-4).ToList();
        var bad = new List<string>();
        var (nb, nc) = (0, 0);
        for (var i = 0; i < 160; i++)
        {
            var column = i % 2 == 1;
            var profile = column ? tubes[r.Next(tubes.Count)] : beams[r.Next(beams.Count)];
            var material = (r.Next(2) == 0 ? SteelGrades.MR250 : SteelGrades.A572Grade50).ToCoreMaterial();
            var length = column ? U(r, 2.5, 6) : U(r, 5, 12);
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            Dictionary<string, string> options = column
                ? new() { [CompositeColumnKeys.Fck] = r.Next(20, 51).ToString(ci) }
                : new()
                {
                    [CompositeBeamKeys.SlabThickness] = U(r, 0.08, 0.16).ToString("0.###", ci), [CompositeBeamKeys.Fck] = r.Next(20, 51).ToString(ci),
                    [CompositeBeamKeys.BeamSpacing] = U(r, 2, 4).ToString("0.##", ci), [CompositeBeamKeys.StudCount] = r.Next(6, 60).ToString(ci),
                    [CompositeBeamKeys.StudDiameter] = r.Next(2) == 0 ? "0.0159" : "0.019",
                };
            SectionForces[] stations;
            if (column)
            {
                var n = -U(r, 100, 1500);
                var (m1, m2, mz) = (U(r, -60, 60), U(r, -60, 60), U(r, -20, 20));
                var v = (m2 - m1) / length;
                stations = [new(0, n, 0, -v, 0, m1, mz), new(length / 2, n, 0, -v, 0, (m1 + m2) / 2, mz / 2), new(length, n, 0, -v, 0, m2, 0)];
            }
            else
            {
                var q = U(r, 5, 60);
                stations = Enumerable.Range(0, 9).Select(k => k * length / 8).Select(x => new SectionForces(x, 0, 0, q * (length / 2 - x), 0, q * x * (length - x) / 2, 0)).ToArray();
            }

            MemberCheckResult a;
            try
            {
                a = Run(profile, material, length, column, options, stations);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException)
            {
                bad.Add($"#{i} {profile.Designation}: a verificação lançou {e.Message}");
                continue;
            }

            if (a.Status == CheckStatus.NotChecked)
                continue;
            if (column) nc++; else nb++;
            var tag = $"#{i} {profile.Designation} L={length:0.##}";
            var ua = Max(a);
            var more = Max(Run(profile, material, length, column, options, stations.Select(f => f with { N = 1.3 * f.N, Vy = 1.3 * f.Vy, Vz = 1.3 * f.Vz, My = 1.3 * f.My, Mz = 1.3 * f.Mz }).ToArray()));
            foreach (var (id, u) in ua)
                if (more.TryGetValue(id, out var u2) && u2 < u * (1 - 1e-6))
                    bad.Add($"{tag}: {id} caiu de {u:0.###} para {u2:0.###} com 30% mais carga");
            var mirrored = Max(Run(profile, material, length, column, options, stations.Reverse().Select(f => f with { X = length - f.X, Vy = -f.Vy, Vz = -f.Vz }).ToArray()));
            foreach (var (id, u) in ua)
                if (!mirrored.TryGetValue(id, out var u2) || Math.Abs(u2 - u) > 1e-6 * Math.Max(1, u))
                    bad.Add($"{tag}: {id} mudou ao espelhar a barra ({u:0.###} → {(mirrored.TryGetValue(id, out var x) ? x.ToString("0.###") : "sumiu")})");
            var composite = a.Checks.Any(c => c.Id.Contains("mist", StringComparison.Ordinal));
            if (a.Status == CheckStatus.Ok && !composite && !a.Notes.Any(PendingChecks.IsPending))
                bad.Add($"{tag}: atende sem a verificação mista ({string.Join(", ", ua.Keys)})");
        }

        Assert.True(nb > 40 && nc > 40, $"só {nb} vigas e {nc} pilares verificados");
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(30)));
    }

    /// <summary>
    /// M_cc de M.3.3 com m = 0,27/(N_e/N − 0,45): passando de N_e/0,45 o expoente trocava de sinal e o aproveitamento caía
    /// de 1.309 para 13 com 30% mais força (achado do sorteio, tubo 100 x 60 x 3,35 de 2,65 m). Agora só cresce.
    /// </summary>
    [Fact]
    public void Pilar_misto_alem_de_N_e_sobre_0_45_nao_melhora_com_mais_forca()
    {
        var c = Tube(false, 0.10, 0.06, 0.00335, 30e3);
        var g = new CodeSteelGrade(345e3, 450e3);
        var ne = Nbr8800CompositeColumn.Axial(c, g, 2.65, 2.65).Find("nbr8800.pilarmisto.lambda")!.Symbols[2].Value;
        var u = new[] { 1.5, 2.0, 2.2, 2.3, 3, 5 }.Select(k => Nbr8800CompositeColumn.Interaction(c, g, 2.65, 2.65, k * ne, 2, 1).Verdict!.Utilization).ToList();
        Assert.All(u.Zip(u.Skip(1)), p => Assert.True(p.Second >= p.First, $"{p.First} → {p.Second}"));
        Assert.All(u, x => Assert.True(double.IsFinite(x)));
    }

    [Fact]
    public void Laje_mista_sorteada()
    {
        var r = new Random(20261230);
        var bad = new List<string>();
        for (var i = 0; i < 300; i++)
        {
            // Fôrma de 50 a 75 mm com 0,80 a 1,25 mm: as propriedades crescem com a espessura da chapa.
            var hf = U(r, 0.05, 0.075);
            var t = U(r, 0.0008, 0.00125);
            var area = t * U(r, 1.2, 1.4);
            var deck = new DeckSection(hf, t, area, hf / 2, hf / 2, area * hf / 4);
            var fck = U(r, 20e3, 40e3);
            var slab = new CompositeSlab(U(r, 0.05, 0.10), fck, Ec(fck));
            var fy = U(r, 250e3, 350e3);
            var tag = $"#{i} hF={hf * 1000:0} t={t * 1000:0.##} tc={slab.Thickness * 1000:0} fck={fck / 1000:0}";
            var m0 = Nbr8800CompositeSlab.PositiveMoment(deck, slab, fy).Resistance;
            if (!(m0 > 0))
                bad.Add($"{tag}: M_Rd = {m0}");
            if (Nbr8800CompositeSlab.PositiveMoment(deck, slab with { Thickness = slab.Thickness + 0.02 }, fy).Resistance < m0 * (1 - 1e-9))
                bad.Add($"{tag}: laje mais grossa baixou o M_Rd");
            if (Nbr8800CompositeSlab.PositiveMoment(deck, slab, fy + 50e3).Resistance < m0 * (1 - 1e-9))
                bad.Add($"{tag}: aço mais forte baixou o M_Rd");
            if (Nbr8800CompositeSlab.PositiveMoment(deck, slab with { Fck = fck + 10e3, Ec = Ec(fck + 10e3) }, fy).Resistance < m0 * (1 - 1e-9))
                bad.Add($"{tag}: f_ck maior baixou o M_Rd");

            var (m, k, span) = (U(r, 50e3, 200e3), U(r, 0, 200), U(r, 2, 4));
            var v1 = Nbr8800CompositeSlab.LongitudinalShear(deck, slab, m, k, 1.25, Nbr8800CompositeSlab.UniformShearSpan(span)).Resistance;
            var v2 = Nbr8800CompositeSlab.LongitudinalShear(deck, slab, m, k, 1.25, Nbr8800CompositeSlab.UniformShearSpan(span * 1.3)).Resistance;
            if (v2 > v1 * (1 + 1e-9))
                bad.Add($"{tag}: vão maior subiu o cisalhamento longitudinal");

            var c = U(r, 0.005, 0.02);
            var vc = Nbr8800CompositeSlab.VerticalShear(c, 0.3, fck).Resistance;
            if (Nbr8800CompositeSlab.VerticalShear(c, 0.3, fck + 10e3).Resistance < vc * (1 - 1e-9) || Nbr8800CompositeSlab.VerticalShear(c * 1.2, 0.3, fck).Resistance < vc * (1 - 1e-9))
                bad.Add($"{tag}: mais concreto baixou o cortante vertical");
        }

        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(30)));
    }

    [Fact]
    public void Sismo_sorteado()
    {
        var r = new Random(20261231);
        var bad = new List<string>();
        var sites = Enum.GetValues<SiteClass>().Where(s => s != SiteClass.F).ToArray();
        for (var i = 0; i < 500; i++)
        {
            var ag = U(r, 0.025, 0.15);
            var site = sites[r.Next(sites.Length)];
            var system = SeismicSystem.All[r.Next(SeismicSystem.All.Count)];
            var importance = new[] { 1.0, 1.25, 1.5 }[r.Next(3)];
            var period = U(r, 0.1, 3);
            Nbr15421Spectrum Sp(double a, double imp, SeismicSystem s) => new(a, site) { System = s, Importance = imp };
            var tag = $"#{i} ag={ag:0.###} {site} R={system.R} I={importance} T={period:0.##}";
            var cs = EquivalentLateralForce.ResponseCoefficient(Sp(ag, importance, system), period);
            if (cs < 0.01 - Rel)
                bad.Add($"{tag}: C_s = {cs} abaixo de 0,01");
            if (EquivalentLateralForce.ResponseCoefficient(Sp(Math.Min(ag * 1.2, 0.15), importance, system), period) < cs - Rel)
                bad.Add($"{tag}: mais aceleração baixou o C_s");
            if (importance < 1.5 && EquivalentLateralForce.ResponseCoefficient(Sp(ag, importance + 0.25, system), period) < cs - Rel)
                bad.Add($"{tag}: mais importância baixou o C_s");
            if (EquivalentLateralForce.ResponseCoefficient(Sp(ag, importance, system), period * 1.3) > cs + Rel)
                bad.Add($"{tag}: período maior subiu o C_s");
            var stiffer = system with { R = system.R + 1 };
            if (EquivalentLateralForce.ResponseCoefficient(Sp(ag, importance, stiffer), period) > cs + Rel)
                bad.Add($"{tag}: R maior subiu o C_s");

            var levels = Enumerable.Range(1, r.Next(1, 12)).Select(n => new SeismicLevel(3 * n, U(r, 100, 2000))).ToList();
            var f = EquivalentLateralForce.Compute(Sp(ag, importance, system), levels, period);
            var w = levels.Sum(l => l.Weight);
            if (Math.Abs(f.BaseShear - cs * w) > Rel * f.BaseShear || Math.Abs(f.Forces.Sum() - f.BaseShear) > 1e-9 * f.BaseShear || f.Forces.Any(x => x < 0))
                bad.Add($"{tag}: forças não somam H = C_s·W ou há força negativa");
            var doubled = EquivalentLateralForce.Compute(Sp(ag, importance, system), levels.Select(l => l with { Weight = 2 * l.Weight }).ToList(), period);
            if (Math.Abs(doubled.BaseShear - 2 * f.BaseShear) > Rel * f.BaseShear)
                bad.Add($"{tag}: H não é proporcional ao peso");
        }

        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(30)));
    }
}
