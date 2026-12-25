using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Wind;

/// <summary>Tipo de edificação da Tabela 31: expoente γ do 1º modo, amortecimento ζ e período T1 aproximado (s).</summary>
public sealed record DynamicBuildingType(string Id, string Description, double? Gamma, double Zeta, Func<double, double>? Period, NormReference Source);

/// <summary>
/// Coordenada do modelo discreto (9.4.1, Figura 19): altura z (m), área de influência A (m²), massa m (t ou kg, a
/// unidade cancela), coeficiente de arrasto Ca e amplitude x da forma modal na direção do vento.
/// </summary>
public sealed record DynamicWindNode(double Z, double Area, double Mass, double Ca, double Amplitude);

/// <summary>Caso de vento dinâmico (9.4) e, por cota de massa: altura, área de influência, força média e flutuante (kN).</summary>
public sealed record DynamicWindCase(LoadCase Case, double Xi, double ReferencePressure,
    IReadOnlyList<(double Z, double Area, double Mean, double Fluctuating)> Levels, IReadOnlyList<string> Warnings);

/// <summary>Forças do vento dinâmico por coordenada (kN): média, flutuante (amplitude máxima) e total.</summary>
public sealed record DynamicWindForces(IReadOnlyList<double> Mean, IReadOnlyList<double> Fluctuating, IReadOnlyList<double> Total, double ReferencePressure)
{
    /// <summary>Forças transversais ao vento, Y = X/3 (9.5), sem o desprendimento de vórtices.</summary>
    public IReadOnlyList<double> Transverse => Total.Select(x => x / 3).ToList();
}

/// <summary>
/// Vento dinâmico na direção do vento, Seção 9 da ABNT NBR 6123:2023 (5.1f do roteiro, ADR 0120): velocidade de projeto,
/// modelo contínuo simplificado (9.3) e modelo discreto (9.4) com a forma modal que a análise modal do Reação devolve.
/// O fator dinâmico ξ vem das Figuras 20 a 24 digitalizadas (<see cref="DynamicFactor"/>) e o C2 da
/// Figura 25 (<see cref="SecondModeCorrection"/>); quem tiver o ξ reduzido de ℓ1/h &gt; 0 pode passá-lo direto.
/// Unidades: m, m/s, kN e kN/m².
/// </summary>
public sealed class DynamicWind
{
    private readonly Nbr6123 _code;
    private readonly Nbr6123.DynamicData _d;

    public DynamicWind(Nbr6123 code)
    {
        _code = code ?? throw new ArgumentNullException(nameof(code));
        _d = code.Raw.Dinamico ?? throw new NotSupportedException($"Vento dinâmico não cadastrado na {code.Designation}:{code.Edition}.");
    }

    /// <summary>Tipos de edificação da Tabela 31.</summary>
    public IReadOnlyList<DynamicBuildingType> BuildingTypes => _d.TiposDeEdificacao.Tipos.Select(t => new DynamicBuildingType(
        t.Id, t.Descricao, t.Gama, t.Zeta,
        t.T1 is { } c ? h => c[0] + c[1] * Math.Pow(h, c[2]) : null,
        _code.Ref(_d.TiposDeEdificacao.Item, _d.TiposDeEdificacao.Tabela))).ToList();

    /// <summary>Velocidade de projeto V̄p = 0,69·V0·S1·S3 (9.2), em m/s.</summary>
    public double DesignSpeed(double v0, double s1, double s3) => _d.VelocidadeProjeto.Fator * v0 * s1 * s3;

    /// <summary>Pressão de referência q̄0 = 0,613·V̄p² (9.3.2), em kN/m².</summary>
    public double ReferencePressure(double designSpeed) => _code.Raw.PressaoDinamica.Constante * designSpeed * designSpeed / 1000;

    /// <summary>Expoente p e parâmetro bm da Tabela 32.</summary>
    public (double P, double Bm) Roughness(TerrainCategory category)
    {
        var r = _d.Rugosidade.Categorias.Single(c => c.Categoria == category.ToString());
        return (r.P, r.Bm);
    }

    /// <summary>
    /// Confere o campo de aplicação de 9.1: recusa f1 &lt; 0,2 Hz e altura &gt; 200 m; devolve falso quando T1 ≤ 1 s
    /// (a resposta flutuante é pequena e o S2 já a cobre).
    /// </summary>
    public bool IsRequired(double height, double f1)
    {
        if (!(f1 > 0) || !(height > 0)) throw new ArgumentOutOfRangeException(nameof(f1), "Altura e frequência devem ser positivas.");
        if (f1 < _d.Limites.FrequenciaMinima) throw new ArgumentOutOfRangeException(nameof(f1), $"9.1: não se aplica com f1 < {_d.Limites.FrequenciaMinima} Hz.");
        if (height > _d.Limites.AlturaMaxima) throw new ArgumentOutOfRangeException(nameof(height), $"9.1: não se aplica com altura acima de {_d.Limites.AlturaMaxima} m.");
        return 1 / f1 > _d.Limites.PeriodoSemEfeito;
    }

    /// <summary>
    /// Modelo contínuo simplificado (9.3.2): q(z) = q̄0·bm²·[(z/zr)^2p + (h/zr)^p·(z/h)^γ·(1 + 2γ)/(1 + γ + p)·ξ], em kN/m².
    /// A força por unidade de altura é q(z)·ℓ1·Ca.
    /// </summary>
    public double ContinuousPressure(double z, double height, double q0, TerrainCategory category, double gamma, double xi)
    {
        var (p, bm) = Roughness(category);
        var zr = _d.AlturaReferencia;
        return q0 * bm * bm * (Math.Pow(z / zr, 2 * p) + Math.Pow(height / zr, p) * Math.Pow(z / height, gamma) * (1 + 2 * gamma) / (1 + gamma + p) * xi);
    }

    /// <summary>
    /// Modelo discreto (9.4.3) para um modo: X̄i = q̄0·bm²·Cai·Ai·(zi/zr)^2p; X̂i = FH·ψi·xi, com
    /// FH = q̄0·bm²·A0·Σβi·xi / Σψi·xi² · ξ e βi = Cai·(Ai/A0)·(zi/zr)^p. A0 e m0 se cancelam. Para o 2º modo, passe
    /// ξ = ξ2*·C2 e use só a parcela flutuante; combine os modos com <see cref="Srss"/>.
    /// </summary>
    public DynamicWindForces Discrete(IReadOnlyList<DynamicWindNode> nodes, double q0, TerrainCategory category, double xi)
    {
        if (nodes is null || nodes.Count == 0) throw new ArgumentException("Informe as coordenadas do modelo discreto.", nameof(nodes));
        if (nodes.Any(n => !(n.Z > 0) || !(n.Area >= 0) || !(n.Mass >= 0))) throw new ArgumentException("Cada coordenada precisa de z > 0, área e massa ≥ 0.", nameof(nodes));
        var (p, bm) = Roughness(category);
        var zr = _d.AlturaReferencia;
        var mean = nodes.Select(n => q0 * bm * bm * n.Ca * n.Area * Math.Pow(n.Z / zr, 2 * p)).ToList();
        var sumBetaX = nodes.Sum(n => n.Ca * n.Area * Math.Pow(n.Z / zr, p) * n.Amplitude);
        var sumPsiX2 = nodes.Sum(n => n.Mass * n.Amplitude * n.Amplitude);
        if (!(sumPsiX2 > 0)) throw new ArgumentException("A forma modal e as massas não podem ser todas nulas.", nameof(nodes));
        var fh = q0 * bm * bm * sumBetaX / sumPsiX2 * xi;
        var fluct = nodes.Select(n => fh * n.Mass * n.Amplitude).ToList();
        return new(mean, fluct, mean.Zip(fluct, (a, b) => a + b).ToList(), q0);
    }

    /// <summary>Abscissa das Figuras 20 a 25: V̄p/(f·L), com L = 1 800 m.</summary>
    public double ReducedSpeed(double designSpeed, double frequency)
    {
        if (!(frequency > 0)) throw new ArgumentOutOfRangeException(nameof(frequency), "A frequência deve ser positiva.");
        return designSpeed / (frequency * Factor.ComprimentoL);
    }

    /// <summary>
    /// Fator dinâmico ξ das Figuras 20 a 24 (9.4.3). Interpola linearmente em V̄p/(fL), em ℓ1/h, na altura h (25, 50, 100
    /// e 200 m) e em ζ (1 % e 2 %); com ζ acima de 2 % usa a curva de 2 % (ξ cai com ζ). Com ℓ1/h = 0 (padrão) dá o maior
    /// ξ de cada altura, a favor da segurança. As curvas de ℓ1/h &gt; 0 só foram lidas nas Categorias I a IV e a partir de
    /// V̄p/(fL) = 0,06; fora disso vale a de ℓ1/h = 0. A curva pontilhada vale para ℓ1/h igual ou acima do seu valor. Fora
    /// das figuras (h &lt; 25 m, ζ &lt; 1 %, V̄p/(fL) fora de 0,01 a 0,15) recusa: o projetista informa ξ. Para o 2º modo,
    /// ξ2 = ξ2*·C2 com ξ2* lido na frequência f2.
    /// </summary>
    public double DynamicFactor(TerrainCategory category, double zeta, double height, double reducedSpeed, double l1OverH = 0)
    {
        var f = Factor;
        if (!(zeta >= f.Paineis.Min(p => p.Zeta) - 1e-12))
            throw new ArgumentOutOfRangeException(nameof(zeta), $"{f.Figuras}: ζ abaixo de 1 % fica fora dos gráficos; informe ξ.");
        if (!(l1OverH >= 0)) throw new ArgumentOutOfRangeException(nameof(l1OverH), "ℓ1/h não pode ser negativo.");
        CheckX(f.VpSobreFL, reducedSpeed, f.Figuras);
        var cat = category.ToString();
        var panels = f.Paineis.Where(p => p.Categoria == cat).OrderBy(p => p.Zeta).ToList();
        var reduced = f.Reduzidas;
        var xsReduced = reduced is null ? null : f.VpSobreFL.Where(x => x >= reduced.VpInicio - 1e-9).ToList();
        double At(Nbr6123.DynamicFactorPanel p)
        {
            var r = l1OverH > 0 && reduced is not null && reducedSpeed >= reduced.VpInicio - 1e-12
                ? reduced.Paineis.SingleOrDefault(q => q.Categoria == p.Categoria && q.Zeta == p.Zeta) : null;
            return AcrossHeight(p.Curvas.Select(c =>
            {
                var xi = AlongX(f.VpSobreFL, c.Xi, reducedSpeed);
                if (r is null) return (c.H, xi);
                var knots = r.Curvas.Where(k => k.H == c.H).OrderBy(k => k.L1h).Select(k => (k.L1h, AlongX(xsReduced!, k.Xi, reducedSpeed))).Prepend((0.0, xi)).ToList();
                return (c.H, AlongKnots(knots, l1OverH));
            }).ToList(), height, f.Figuras);
        }
        var lo = panels.LastOrDefault(p => p.Zeta <= zeta + 1e-12) ?? panels[0];
        var hi = panels.FirstOrDefault(p => p.Zeta >= zeta - 1e-12) ?? panels[^1];
        if (lo == hi) return At(lo);
        var t = (zeta - lo.Zeta) / (hi.Zeta - lo.Zeta);
        return At(lo) + t * (At(hi) - At(lo));
    }

    /// <summary>Coeficiente C2 da Figura 25 para o 2º modo de flexão (9.4.3), interpolado em V̄p/(f2·L) e em h.</summary>
    public double SecondModeCorrection(double height, double reducedSpeed)
    {
        var c = _d.C2 ?? throw new NotSupportedException($"C2 não cadastrado na {_code.Designation}:{_code.Edition}.");
        return InterpolateCurves(c.Curvas.Select(k => (k.H, (IReadOnlyList<double>)k.C2)).ToList(), c.VpSobreFL, height, reducedSpeed, c.Figura);
    }

    private Nbr6123.DynamicFactorData Factor => _d.FatorDinamico ?? throw new NotSupportedException($"Fator dinâmico não cadastrado na {_code.Designation}:{_code.Edition}.");

    private static double InterpolateCurves(IReadOnlyList<(double H, IReadOnlyList<double> Y)> curves, IReadOnlyList<double> xs, double height, double x, string source)
    {
        CheckX(xs, x, source);
        return AcrossHeight(curves.Select(c => (c.H, AlongX(xs, c.Y, x))).ToList(), height, source);
    }

    private static void CheckX(IReadOnlyList<double> xs, double x, string source)
    {
        if (!(x >= xs[0] - 1e-12 && x <= xs[^1] + 1e-12))
            throw new ArgumentOutOfRangeException(nameof(x), $"{source}: V̄p/(fL) = {x:0.###} fora de {xs[0]} a {xs[^1]}; informe o valor.");
    }

    private static double AlongX(IReadOnlyList<double> xs, IReadOnlyList<double> y, double x) => AlongKnots(xs.Zip(y).ToList(), x);

    /// <summary>Interpolação linear por trechos; fora dos nós repete a ponta.</summary>
    private static double AlongKnots(IReadOnlyList<(double X, double Y)> k, double x)
    {
        if (x <= k[0].X) return k[0].Y;
        if (x >= k[^1].X) return k[^1].Y;
        var i = 0;
        while (x > k[i + 1].X) i++;
        return k[i].Y + (x - k[i].X) / (k[i + 1].X - k[i].X) * (k[i + 1].Y - k[i].Y);
    }

    private static double AcrossHeight(IReadOnlyList<(double H, double V)> values, double height, string source)
    {
        var hs = values.OrderBy(c => c.H).ToList();
        if (!(height >= hs[0].H - 1e-9 && height <= hs[^1].H + 1e-9))
            throw new ArgumentOutOfRangeException(nameof(height), $"{source}: h = {height:0.#} m fora de {hs[0].H} a {hs[^1].H} m; informe o valor.");
        return AlongKnots(hs, height);
    }

    /// <summary>
    /// Caso de vento dinâmico na direção do vento pelo 1º ou pelo 2º modo (9.4.1 a 9.4.3, <paramref name="mode"/>; no
    /// 2º, ξ2 = ξ2*·C2 pela frequência dele) a partir da análise modal: cada cota
    /// com massa é uma coordenada do modelo discreto (Figura 19), com a soma das massas dos nós dela, a amplitude
    /// média ponderada pela massa e a área de influência largura × metade dos vãos até as cotas vizinhas (o chão
    /// embaixo). ℓ1 = ΣA/h entra no ξ (Figuras 20 a 24); fora das curvas de ℓ1/h &gt; 0 usa ℓ1/h = 0, a favor da
    /// segurança. A força de cada cota (média + flutuante) vai para os nós dela na proporção da massa, no sentido do
    /// vento. <paramref name="direction"/> em graus, múltiplo de 90; <paramref name="amplitude"/> é o deslocamento do
    /// modo na direção do vento por nó (o sinal é ajustado para o topo andar com o vento); <paramref name="ca"/> é o
    /// coeficiente de arrasto (Figuras 4 e 5); <paramref name="width"/> é a largura ℓ1 da face batida (padrão: a
    /// extensão dos nós na direção perpendicular ao vento). Unidades: m, t, Hz, kN.
    /// </summary>
    public DynamicWindCase AlongWindCase(
        StructuralModel model, double direction, IReadOnlyDictionary<int, double> masses, IReadOnlyDictionary<int, double> amplitude,
        double frequency, double v0, double s1, double s3, TerrainCategory category, double zeta, double ca, double? width = null, int mode = 1)
    {
        if (mode is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(mode), "O modelo discreto da 9.4 trata o 1º e o 2º modo de flexão.");
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(masses);
        ArgumentNullException.ThrowIfNull(amplitude);
        if (Math.Abs(Math.IEEERemainder(direction, 90)) > 1e-9) throw new ArgumentException("Só direções múltiplas de 90°.", nameof(direction));
        if (!(ca > 0)) throw new ArgumentOutOfRangeException(nameof(ca), "O coeficiente de arrasto deve ser positivo.");
        var rad = direction * Math.PI / 180;
        var (wx, wy) = (Math.Round(Math.Cos(rad)), Math.Round(Math.Sin(rad)));
        var all = model.Nodes.ToList();
        var z0 = all.Min(n => n.Z);
        var b = width ?? (wx != 0 ? all.Max(n => n.Y) - all.Min(n => n.Y) : all.Max(n => n.X) - all.Min(n => n.X));
        if (!(b > 0)) throw new ArgumentOutOfRangeException(nameof(width), "A largura da face batida deve ser positiva.");
        var floors = all.Where(n => masses.GetValueOrDefault(n.Id) > 0 && n.Z - z0 > 1e-6)
            .GroupBy(n => Math.Round(n.Z - z0, 3)).OrderBy(g => g.Key)
            .Select(g => (Z: g.Key, Nodes: g.ToList(), Mass: g.Sum(n => masses[n.Id]),
                Amplitude: g.Sum(n => masses[n.Id] * amplitude.GetValueOrDefault(n.Id)) / g.Sum(n => masses[n.Id])))
            .ToList();
        if (floors.Count == 0) throw new ArgumentException("Nenhum nó com massa acima da base.", nameof(masses));
        var sign = floors[^1].Amplitude < 0 ? -1 : 1;
        var h = floors[^1].Z;
        var areas = floors.Select((f, i) => b * ((i + 1 < floors.Count ? floors[i + 1].Z : f.Z) - (i > 0 ? floors[i - 1].Z : 0)) / 2).ToList();
        var warnings = new List<string>();
        var vp = DesignSpeed(v0, s1, s3);
        var q0 = ReferencePressure(vp);
        if (mode == 1 && !IsRequired(h, frequency)) warnings.Add($"T1 = {1 / frequency:0.##} s ≤ {_d.Limites.PeriodoSemEfeito:0.#} s: pela 9.1 o vento estático basta.");
        var reduced = ReducedSpeed(vp, frequency);
        var l1h = areas.Sum() / h / h;
        double xi;
        try { xi = DynamicFactor(category, zeta, h, reduced, l1h); }
        catch (ArgumentOutOfRangeException) when (l1h > 0)
        {
            xi = DynamicFactor(category, zeta, h, reduced);
            warnings.Add($"ξ com ℓ1/h = 0 (a favor da segurança): ℓ1/h = {l1h:0.##} fica fora das curvas lidas.");
        }
        // 2º modo (9.4.3): ξ2 = ξ2*·C2, com ξ2* das Figuras 20 a 24 pela frequência do 2º modo e C2 da Figura 25.
        if (mode == 2) xi *= SecondModeCorrection(h, reduced);
        if (floors.Count < 10) warnings.Add($"Modelo discreto com {floors.Count} cotas de massa; a 9.4.1 indica cerca de 10 para boa precisão.");
        warnings.Add(mode == 1
            ? "1º modo (9.4.3). Com o 2º modo (mode: 2), combine os efeitos dos dois casos pela raiz da soma dos quadrados (9.4.4, DynamicWind.Srss). Transversal: Y = X/3 (9.5)."
            : "2º modo (9.4.3, ξ2 = ξ2*·C2). Combine os efeitos deste caso e do 1º modo pela raiz da soma dos quadrados (9.4.4, DynamicWind.Srss); não some os casos. Transversal: Y = X/3 (9.5).");
        var forces = Discrete(floors.Select((f, i) => new DynamicWindNode(f.Z, areas[i], f.Mass, ca, sign * f.Amplitude)).ToList(), q0, category, xi);
        var load = new LoadCase($"Vento dinâmico {direction:0}°{(mode == 2 ? " (2º modo)" : "")}") { Nature = LoadNature.Wind };
        load.Description = string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"{_code.Designation}:{_code.Edition}, gerado pelo Reação: vento dinâmico na direção do vento a {direction:0}° (9.4, {mode}º modo), f{mode} = {frequency:0.###} Hz, V̄p = {vp:0.##} m/s, ξ = {xi:0.###}, Ca = {ca:0.##}.");
        for (var i = 0; i < floors.Count; i++)
            foreach (var n in floors[i].Nodes)
            {
                var f = forces.Total[i] * masses[n.Id] / floors[i].Mass;
                load.Add(new NodalLoad(n, Fx: f * wx, Fy: f * wy));
            }
        return new DynamicWindCase(load, xi, q0, floors.Select((f, i) => (f.Z, areas[i], forces.Mean[i], forces.Fluctuating[i])).ToList(), warnings);
    }

    /// <summary>Combinação dos modos pela raiz quadrada da soma dos quadrados (9.4.4), termo a termo.</summary>
    public static IReadOnlyList<double> Srss(IReadOnlyList<double> mode1, IReadOnlyList<double> mode2) =>
        mode1.Zip(mode2, (a, b) => Math.Sqrt(a * a + b * b)).ToList();

    /// <summary>S3 do conforto humano (9.6.2): período de recorrência de 1 ano.</summary>
    public const double ComfortS3 = 0.54;

    /// <summary>
    /// Amplitude máxima de aceleração no modo j a uma altura (9.6.1): a = 4π²·f²·u, com u (m) a amplitude máxima de
    /// deslocamento ali pela parcela flutuante X̂ calculada com S3 = <see cref="ComfortS3"/>. Resultado em m/s².
    /// </summary>
    public static double ComfortAcceleration(double frequency, double displacement)
    {
        if (!(frequency > 0)) throw new ArgumentOutOfRangeException(nameof(frequency), "A frequência deve ser positiva.");
        return 4 * Math.PI * Math.PI * frequency * frequency * Math.Abs(displacement);
    }

    /// <summary>
    /// Aceleração-limite do conforto humano (9.6.2, Figura 26, de 0,06 a 1,00 Hz): 0,01·k0·f^−0,445 m/s², k0 = 6,12 em
    /// escritórios e comércio, 4,08 em residências. Com <paramref name="monitored"/> (edifício acima de 200 m com
    /// monitoração conhecida dos usuários, 9.6.3 e), 1,15 vez esse valor. Uso misto: confira cada destinação no andar
    /// de maior aceleração (9.6.3 a).
    /// </summary>
    public static double ComfortLimit(double frequency, bool residential, bool monitored = false)
    {
        if (!(frequency >= 0.06 && frequency <= 1.0))
            throw new ArgumentOutOfRangeException(nameof(frequency), "A expressão da 9.6.2 vale de 0,06 Hz a 1,00 Hz; fora disso, leia a Figura 26.");
        return 0.01 * (residential ? 4.08 : 6.12) * Math.Pow(frequency, -0.445) * (monitored ? 1.15 : 1);
    }
}
