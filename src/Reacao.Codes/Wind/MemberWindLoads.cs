using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Wind;

/// <summary>Caso de vento sobre barras: o caso, a área de sombra total Ae (m²) e os avisos.</summary>
public sealed record MemberWindCase(LoadCase Case, double ShadowArea, IReadOnlyList<string> Warnings);

/// <summary>
/// Vento sobre barras e reticulados da Seção 8 da ABNT NBR 6123:2023 como carga distribuída nas barras (ADR 0120).
/// Fa = Ca·q·Ae (8.3 e 8.5) repartida pelas áreas de sombra: cada barra recebe, por metro, Ca·q(z)·c·sen α na direção
/// do vento, com c a largura da seção vista pelo vento e α o ângulo entre o vento e o eixo da barra (c·ℓ·sen α é a
/// projeção da barra no plano perpendicular ao vento). O Ca do conjunto vem de <see cref="MemberWind"/>.
/// </summary>
public static class MemberWindLoads
{
    private const double Tolerance = 1e-9;

    /// <summary>
    /// Pressão dinâmica q(z) em kN/m², com z medido do terreno em <paramref name="groundZ"/>, pela S2 da classe dada.
    /// </summary>
    public static Func<double, double> Pressure(
        Nbr6123 code, double v0, double s1, TerrainCategory category, BuildingClass buildingClass, int s3Group, double groundZ = 0)
    {
        ArgumentNullException.ThrowIfNull(code);
        var s3 = code.S3(s3Group).Value;
        return z => code.DynamicPressure(code.CharacteristicSpeed(v0, s1, code.S2(category, buildingClass, Math.Max(z - groundZ, 1e-6)).Value, s3));
    }

    /// <summary>
    /// Caso de vento horizontal a <paramref name="direction"/> graus (de X para Y, sentido para onde o vento sopra) sobre
    /// as barras dadas, com um Ca para todas (reticulado, Figuras 12 e 15 e Can de 8.4). A carga entra em X e Y globais,
    /// por metro de barra, com q na cota do meio de cada barra. Barra sem largura conhecida fica de fora, com aviso.
    /// </summary>
    public static MemberWindCase Lattice(
        string name, IEnumerable<Member> members, double ca, Func<double, double> pressure, double direction)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(pressure);
        if (!(ca > 0) || !double.IsFinite(ca)) throw new ArgumentOutOfRangeException(nameof(ca), "Ca deve ser positivo.");
        var rad = direction * Math.PI / 180;
        var wind = new Vector3(Math.Cos(rad), Math.Sin(rad), 0);
        var load = new LoadCase(name) { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, 0) };
        var warnings = new List<string>();
        var area = 0.0;
        foreach (var m in members)
        {
            var width = ShadowWidth(m, wind);
            if (width is null)
            {
                warnings.Add($"Barra {m.Id} sem vento: a seção \"{m.Section.Name}\" não tem dimensões (perfil de catálogo ou contorno).");
                continue;
            }
            if (width.Value < Tolerance) continue;
            area += width.Value * m.Length;
            var z = (m.StartPoint.Z + m.EndPoint.Z) / 2;
            var f = ca * pressure(z) * width.Value;
            if (Math.Abs(wind.X) > Tolerance) load.Add(new MemberUniformLoad(m, LoadDirection.GlobalX, f * wind.X));
            if (Math.Abs(wind.Y) > Tolerance) load.Add(new MemberUniformLoad(m, LoadDirection.GlobalY, f * wind.Y));
        }
        return new MemberWindCase(load, area, warnings);
    }

    /// <summary>
    /// Reticulados planos paralelos (8.3 e 8.4) com o vento perpendicular aos planos. Os planos saem das barras: cada
    /// grupo de barras com as duas pontas à mesma distância ao longo do vento e contorno de área não nula. Em cada plano,
    /// φ = Ae/A (A = área do contorno convexo dos nós projetados) e o Ca de cada barra vem da Figura 12 (faces planas)
    /// ou da Figura 13 (tubo e barra redonda, Re = 70 000·Vk·d com Vk de q na cota da barra), proporcional às áreas de
    /// sombra. O primeiro plano a barlavento recebe o Ca cheio; cada plano seguinte é multiplicado por η (Figura 14)
    /// pelo φ do plano anterior e por e/hb (e = afastamento, hb = altura do plano anterior, a menor dimensão do seu
    /// contorno). Barras fora dos planos (ligações entre eles) recebem o Ca do φ do primeiro plano, sem proteção.
    /// </summary>
    public static MemberWindCase PlaneLattices(string name, IEnumerable<Member> members, Nbr6123 code, Func<double, double> pressure, double direction)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(pressure);
        var list = members?.ToList() ?? throw new ArgumentNullException(nameof(members));
        var bars = new MemberWind(code);
        var wind = Direction(direction);
        var across = new Vector3(-wind.Y, wind.X, 0);
        double S(Node n) => n.X * wind.X + n.Y * wind.Y;
        var planes = list.Where(m => Math.Abs(S(m.Start) - S(m.End)) < 1e-3)
            .GroupBy(m => Math.Round(S(m.Start), 3)).OrderBy(g => g.Key)
            .Select(g => (S: g.Key, Members: g.ToList(), Contour: Contour(g, across)))
            .Where(p => p.Contour.Area > 1e-6).ToList();
        if (planes.Count == 0) throw new ArgumentException("Nenhum reticulado plano perpendicular ao vento: 8.4 trata o vento perpendicular aos planos.", nameof(direction));
        var load = new LoadCase(name) { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, 0) };
        var warnings = new List<string>();
        var phis = planes.Select(p => p.Members.Sum(m => (ShadowWidth(m, wind) ?? 0) * m.Length) / p.Contour.Area).ToList();
        var inPlane = new HashSet<Member>();
        var area = 0.0;
        for (var k = 0; k < planes.Count; k++)
        {
            var eta = k == 0 ? 1.0 : bars.Shielding(Math.Min(phis[k - 1], 1), (planes[k].S - planes[k - 1].S) / planes[k - 1].Contour.Depth);
            warnings.Add($"Reticulado {k + 1}: φ = {phis[k]:0.###}{(k == 0 ? "" : $", η = {eta:0.###} (Figura 14, e/hb = {(planes[k].S - planes[k - 1].S) / planes[k - 1].Contour.Depth:0.##})")}.");
            foreach (var m in planes[k].Members)
            {
                inPlane.Add(m);
                area += Apply(load, warnings, m, bars, code, Math.Min(phis[k], 1), eta, pressure, wind);
            }
        }
        var others = list.Where(m => !inPlane.Contains(m)).ToList();
        foreach (var m in others) area += Apply(load, warnings, m, bars, code, Math.Min(phis[0], 1), 1, pressure, wind);
        if (others.Count > 0) warnings.Add($"{others.Count} barra(s) fora dos reticulados planos com o Ca do primeiro, sem proteção.");
        return new MemberWindCase(load, area, warnings);
    }

    /// <summary>
    /// Torre reticulada de seção quadrada ou triangular equilátera (8.5): Fa = Ca·q·Ae, com Ae a área de sombra da face
    /// de barlavento (barras com as duas pontas nessa face) e φ = Ae/A pelo contorno dela. Ca pela Figura 15 (faces
    /// planas, com Kα na quadrada: 1 + α/125 até 1,16) ou pelas Figuras 16 a 18 (tubo e barra redonda; na quadrada com
    /// vento oblíquo, linear em α entre a Figura 16, α = 0°, e a 17, α = 45°). A força vai para todas as barras dadas,
    /// proporcional à área de sombra de cada uma na direção do vento, de modo que a soma é Ca·q·Ae.
    /// <paramref name="faceDirection"/> é a direção em planta (graus) da normal externa de uma das faces. Para torre de
    /// φ variável na altura, chame por trecho.
    /// </summary>
    public static MemberWindCase Tower(
        string name, IEnumerable<Member> members, Nbr6123 code, TowerSection section, Func<double, double> pressure, double direction, double faceDirection = 0)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(pressure);
        var list = members?.ToList() ?? throw new ArgumentNullException(nameof(members));
        var bars = new MemberWind(code);
        var wind = Direction(direction);
        var step = section == TowerSection.Square ? 90 : 120;
        var normals = Enumerable.Range(0, 360 / step).Select(k => Direction(faceDirection + k * step)).ToList();
        var n = normals.MinBy(v => Vector3.Dot(v, wind));
        var alpha = Math.Acos(Math.Clamp(-Vector3.Dot(n, wind), -1, 1)) * 180 / Math.PI;
        // Face de barlavento: em cada cota, os nós mais avançados na normal dela (vale para torre afunilada).
        var nodes = list.SelectMany(m => new[] { m.Start, m.End }).Distinct().ToList();
        double D(Node p) => p.X * n.X + p.Y * n.Y;
        var front = nodes.GroupBy(p => Math.Round(p.Z, 3)).ToDictionary(g => g.Key, g => g.Max(D));
        bool OnFace(Node p) => D(p) >= front[Math.Round(p.Z, 3)] - 1e-3;
        var face = list.Where(m => OnFace(m.Start) && OnFace(m.End)).ToList();
        var contour = Contour(face, new Vector3(-n.Y, n.X, 0));
        if (!(contour.Area > 1e-6)) throw new ArgumentException("A face de barlavento da torre não tem contorno: confira as barras e a direção das faces.", nameof(members));
        var ae = face.Sum(m => (ShadowWidth(m, n * -1) ?? 0) * m.Length);
        var phi = Math.Min(ae / contour.Area, 1);
        var all = list.Sum(m => (ShadowWidth(m, wind) ?? 0) * m.Length);
        if (!(all > 0)) throw new ArgumentException("As barras não têm área de sombra.", nameof(members));
        var kAlpha = bars.TowerAngleFactor(section, alpha);
        var load = new LoadCase(name) { Nature = LoadNature.Wind, WindOrigin = new WindCaseOrigin(direction, 0) };
        var warnings = new List<string> { $"Torre {(section == TowerSection.Square ? "quadrada" : "triangular")}: face de barlavento com φ = {phi:0.###} e Ae = {ae:0.###} m², α = {alpha:0.#}°{(section == TowerSection.Square ? $", Kα = {kAlpha:0.###} nas barras de faces planas" : "")}." };
        double Ca(Member m, double z)
        {
            if (!IsCircular(m.Section)) return bars.Tower(section, phi) * kAlpha;
            var re = bars.Reynolds(Math.Sqrt(pressure(z) / code.DynamicPressure(1)), m.Section.Bounds!.YMax - m.Section.Bounds.YMin);
            if (section == TowerSection.Triangle) return bars.CircularTower(TowerWind.TriangleFace, phi, re);
            var t = Math.Min(alpha, 90 - alpha) / 45;
            return (1 - t) * bars.CircularTower(TowerWind.SquareFace, phi, re) + t * bars.CircularTower(TowerWind.SquareDiagonal, phi, re);
        }
        foreach (var m in list) Apply(load, warnings, m, pressure, wind, z => Ca(m, z) * ae / all);
        return new MemberWindCase(load, ae, warnings);
    }

    private static Vector3 Direction(double degrees)
    {
        var rad = degrees * Math.PI / 180;
        return new Vector3(Math.Cos(rad), Math.Sin(rad), 0);
    }

    // Ca da barra no reticulado plano: Figura 12 ou 13 conforme a seção, vezes η.
    private static double Apply(LoadCase load, List<string> warnings, Member m, MemberWind bars, Nbr6123 code, double phi, double eta, Func<double, double> pressure, Vector3 wind) =>
        Apply(load, warnings, m, pressure, wind, z => eta * (IsCircular(m.Section)
            ? bars.CircularPlaneLattice(phi, bars.Reynolds(Math.Sqrt(pressure(z) / code.DynamicPressure(1)), m.Section.Bounds!.YMax - m.Section.Bounds.YMin))
            : bars.PlaneLattice(phi)));

    // Carga Ca(z)·q(z)·c·sen α por metro na direção do vento, com z no meio da barra; devolve a área de sombra.
    private static double Apply(LoadCase load, List<string> warnings, Member m, Func<double, double> pressure, Vector3 wind, Func<double, double> ca)
    {
        var width = ShadowWidth(m, wind);
        if (width is null)
        {
            warnings.Add($"Barra {m.Id} sem vento: a seção \"{m.Section.Name}\" não tem dimensões (perfil de catálogo ou contorno).");
            return 0;
        }
        if (width.Value < Tolerance) return 0;
        var z = (m.StartPoint.Z + m.EndPoint.Z) / 2;
        var f = ca(z) * pressure(z) * width.Value;
        if (Math.Abs(wind.X) > Tolerance) load.Add(new MemberUniformLoad(m, LoadDirection.GlobalX, f * wind.X));
        if (Math.Abs(wind.Y) > Tolerance) load.Add(new MemberUniformLoad(m, LoadDirection.GlobalY, f * wind.Y));
        return width.Value * m.Length;
    }

    // Contorno convexo dos nós das barras projetados no plano (u, z), u ao longo de `across`: área e menor dimensão.
    private static (double Area, double Depth) Contour(IEnumerable<Member> members, Vector3 across)
    {
        var pts = members.SelectMany(m => new[] { m.Start, m.End }).Select(p => (U: p.X * across.X + p.Y * across.Y, p.Z))
            .Distinct().OrderBy(p => p.U).ThenBy(p => p.Z).ToList();
        if (pts.Count < 3) return (0, 0);
        double Cross((double U, double Z) o, (double U, double Z) a, (double U, double Z) b) => (a.U - o.U) * (b.Z - o.Z) - (a.Z - o.Z) * (b.U - o.U);
        var hull = new List<(double U, double Z)>();
        foreach (var pass in new[] { pts, Enumerable.Reverse(pts).ToList() })
        {
            var start = hull.Count;
            foreach (var p in pass)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], p) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        var area = 0.0;
        for (var i = 0; i < hull.Count; i++) area += hull[i].U * hull[(i + 1) % hull.Count].Z - hull[(i + 1) % hull.Count].U * hull[i].Z;
        return (Math.Abs(area) / 2, Math.Min(pts.Max(p => p.U) - pts.Min(p => p.U), pts.Max(p => p.Z) - pts.Min(p => p.Z)));
    }

    /// <summary>
    /// Área de sombra por metro de barra, c·sen α (m²/m), para o vento na direção unitária <paramref name="wind"/>. Tubo
    /// e barra redonda do catálogo dão c = d; as demais seções usam o retângulo envolvente (<see cref="Section.Bounds"/>)
    /// projetado na reta perpendicular ao vento dentro do plano da seção. Nulo quando a seção não tem dimensões.
    /// </summary>
    public static double? ShadowWidth(Member member, Vector3 wind)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (member.Section.Bounds is not { } b) return null;
        var r = member.LocalAxes();
        var x = new Vector3(r[0, 0], r[0, 1], r[0, 2]);
        var y = new Vector3(r[1, 0], r[1, 1], r[1, 2]);
        var z = new Vector3(r[2, 0], r[2, 1], r[2, 2]);
        var normal = wind - x * Vector3.Dot(wind, x);
        var sin = normal.Length;
        if (sin < Tolerance) return 0;
        var (wy, wz) = (b.YMax - b.YMin, b.ZMax - b.ZMin);
        if (IsCircular(member.Section)) return wy * sin;
        // reta da seção perpendicular ao vento: p = x × n̂; o retângulo projeta wy·|p·y| + wz·|p·z|.
        var p = Vector3.Cross(x, normal * (1 / sin));
        return (wy * Math.Abs(Vector3.Dot(p, y)) + wz * Math.Abs(Vector3.Dot(p, z))) * sin;
    }

    private static bool IsCircular(Section section)
    {
        if (section.Profile is not { } reference) return false;
        var catalog = ProfileCatalogs.All.FirstOrDefault(c => c.Name == reference.Catalog);
        return catalog is not null && catalog.TryFind(reference.Designation, out var profile)
            && profile.Shape is ProfileShape.CircularTube or ProfileShape.RoundBar;
    }
}
