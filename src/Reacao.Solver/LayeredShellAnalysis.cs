using Reacao.Core.Model;
using Reacao.Solver.Linear;

namespace Reacao.Solver;

/// <summary>Material de uma camada de casca, em estado plano de tensões, com história.</summary>
public abstract record LayerMaterial
{
    /// <summary>Número de variáveis de estado guardadas por ponto da camada.</summary>
    internal abstract int StateSize { get; }

    /// <summary>
    /// Tensões [σx, σy, τxy] e matriz tangente para as deformações [εx, εy, γxy] (eixos locais do elemento), a
    /// partir do estado confirmado; o estado novo é gravado em <paramref name="trial"/>.
    /// </summary>
    internal abstract (double[] Stress, double[,] Tangent) Update(double[] strain, double[] committed, double[] trial);

    /// <summary>
    /// O mesmo, gravando em matrizes de quem chama (tamanho das deformações): o laço das camadas passa aqui milhões de
    /// vezes, e criar as matrizes tomava um quarto do tempo da ligação elastoplástica.
    /// </summary>
    internal virtual void Update(double[] strain, double[] committed, double[] trial, double[] stress, double[,] tangent)
    {
        var (s, t) = Update(strain, committed, trial);
        Array.Copy(s, stress, s.Length);
        Array.Copy(t, tangent, t.Length);
    }

    /// <summary>
    /// O material aceita também as distorções transversais da camada ([εx, εy, γxy, γxz, γyz]) e devolve 5 tensões e
    /// a tangente 5×5. As camadas que não aceitam ficam com o cortante transversal elástico do modelo linear.
    /// </summary>
    internal virtual bool TransverseShear => false;

    /// <summary>Deformação plástica equivalente acumulada guardada no estado (zero nos materiais sem plasticidade).</summary>
    internal virtual double PlasticStrain(double[] state) => 0;

    /// <summary>Tensão de von Mises até a qual o material virgem é elástico linear; nulo quando não é esse o critério.</summary>
    internal virtual double? ElasticLimit => null;

    /// <summary>O material ajustado a um elemento de tamanho <paramref name="size"/> (regularização do amolecimento).</summary>
    internal virtual LayerMaterial ForLength(double size) => this;

    /// <summary>O material com as direções giradas de <paramref name="angle"/> em torno do z local (armaduras).</summary>
    internal virtual LayerMaterial Rotated(double angle) => this;

    /// <summary>
    /// A camada flui (concreto) na análise em etapas com grandes deslocamentos e fluência das cascas: a fluência é
    /// φ vezes a deformação elástica inicial da variação de tensão, C0⁻¹·Δσ. Armaduras e aço não fluem.
    /// </summary>
    public bool Creeps { get; init; }

    /// <summary>Tensões do material virgem.</summary>
    internal double[] Stress(double[] strain) => Update(strain, new double[StateSize], new double[StateSize]).Stress;

    /// <summary>Elástico linear isotrópico.</summary>
    public static LayerMaterial Elastic(double modulus, double poisson) => new ElasticLayer(modulus, poisson);

    /// <summary>
    /// Elastoplástico perfeito com o critério de von Mises em estado plano de tensões (aço): retorno à superfície de
    /// escoamento e tangente consistente (Simo e Taylor, "A return mapping algorithm for plane stress
    /// elastoplasticity", IJNME, 1986). Guarda a deformação plástica: descarrega com o módulo elástico.
    /// </summary>
    /// <param name="hardening">
    /// Módulo plástico H do encruamento isotrópico linear (kN/m²): a tensão de escoamento passa a ser fy + H·ε̄p, com
    /// ε̄p a deformação plástica equivalente acumulada. Zero (padrão) é perfeitamente plástico. Na tração uniaxial a
    /// inclinação do trecho plástico é E·H/(E + H); para uma inclinação E_t, H = E·E_t/(E − E_t) (E_t = E/1000 dá
    /// H = E/999).
    /// </param>
    public static LayerMaterial VonMises(double modulus, double poisson, double yieldStress, double hardening = 0)
    {
        if (!(double.IsFinite(modulus) && modulus > 0) || !(poisson > -1 && poisson < 0.5) || !(double.IsFinite(yieldStress) && yieldStress > 0)
            || !(double.IsFinite(hardening) && hardening >= 0))
        {
            throw new ArgumentException($"Camada de von Mises: E e tensão de escoamento finitos e positivos, H finito e não negativo, −1 < ν < 0,5 (recebeu E = {modulus}, ν = {poisson}, fy = {yieldStress}, H = {hardening}).");
        }

        return new VonMisesLayer(modulus, poisson, yieldStress, hardening);
    }

    /// <summary>
    /// Concreto com fissuração distribuída de direção variável: a lei uniaxial é aplicada a cada deformação principal
    /// e as tensões são giradas de volta (modelo de fissura rotativa, sem efeito de Poisson; Cook, Malkus e Plesha,
    /// 3ª ed., seção 17.6, materiais sem resistência à tração). Cada direção principal (a maior e a menor) guarda a
    /// história da lei uniaxial: esmagamento, deformação residual e abertura de fissura.
    /// </summary>
    public static LayerMaterial Concrete(UniaxialMaterial law) => new PrincipalLayer(law);

    /// <summary>
    /// Armadura distribuída numa direção (ângulo em radianos a partir do eixo x local, ou a partir da direção
    /// <see cref="ShellElement.MaterialDirection"/> projetada no plano do elemento, quando a casca a tem): a espessura
    /// da camada é a área de aço por unidade de largura. Com malha de triângulos, o eixo x local muda de elemento
    /// para elemento; informe a direção do material na casca para a armadura seguir uma direção global.
    /// </summary>
    public static LayerMaterial Reinforcement(UniaxialMaterial law, double angle = 0) => new BarLayer(law, angle);

    private static double[,] Outer(double factor, double[] a, double[] b)
    {
        var m = new double[3, 3];
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                m[i, j] = factor * a[i] * b[j];
            }
        }

        return m;
    }

    private sealed record ElasticLayer(double Modulus, double Poisson) : LayerMaterial
    {
        internal override int StateSize => 0;

        internal override (double[], double[,]) Update(double[] e, double[] committed, double[] trial)
        {
            var c = Modulus / (1 - Poisson * Poisson);
            double[,] d = { { c, c * Poisson, 0 }, { c * Poisson, c, 0 }, { 0, 0, c * (1 - Poisson) / 2 } };
            return (new[] { c * (e[0] + Poisson * e[1]), c * (e[1] + Poisson * e[0]), c * (1 - Poisson) / 2 * e[2] }, d);
        }
    }

    /// <summary>
    /// Estado: deformação plástica [εx, εy, γxy], a deformação plástica equivalente acumulada e as distorções plásticas
    /// transversais [γxz, γyz]. Com 5 deformações (cortante transversal da camada, σz = 0 como no PlateFiber do
    /// OpenSees) o critério é o J2 completo, σ̄² = σx² − σx·σy + σy² + 3·(τxy² + τxz² + τyz²); com 3, o estado plano.
    /// </summary>
    private sealed record VonMisesLayer(double Modulus, double Poisson, double YieldStress, double Hardening) : LayerMaterial
    {
        internal override int StateSize => 6;

        internal override double PlasticStrain(double[] state) => state[3];

        internal override bool TransverseShear => true;

        internal override double? ElasticLimit => YieldStress;

        // Componentes de cortante: γxy e, com 5 deformações, γxz e γyz (plásticas nos índices 2, 4 e 5 do estado).
        private static readonly (int Strain, int State)[] InPlane = [(2, 2)], WithTransverse = [(2, 2), (3, 4), (4, 5)];

        internal override (double[], double[,]) Update(double[] strain, double[] committed, double[] trial)
        {
            var stress = new double[strain.Length];
            var tangent = new double[strain.Length, strain.Length];
            Update(strain, committed, trial, stress, tangent);
            return (stress, tangent);
        }

        private static double Mises(double a, double b, ReadOnlySpan<double> tau, double divisor = 1)
        {
            var sum = 0.0;
            foreach (var t in tau)
            {
                var x = t / divisor;
                sum += x * x;
            }

            return Math.Sqrt(a * a - a * b + b * b + 3 * sum);
        }

        internal override void Update(double[] strain, double[] committed, double[] trial, double[] stress, double[,] tangent)
        {
            var m = strain.Length;
            var c = Modulus / (1 - Poisson * Poisson);
            var g = Modulus / (2 * (1 + Poisson));
            var shearSlots = m == 5 ? WithTransverse : InPlane;
            double ex = strain[0] - committed[0], ey = strain[1] - committed[1];
            double sx = c * (ex + Poisson * ey), sy = c * (ey + Poisson * ex);
            Span<double> tau = stackalloc double[shearSlots.Length];
            for (var k = 0; k < tau.Length; k++)
            {
                tau[k] = g * (strain[shearSlots[k].Strain] - committed[shearSlots[k].State]);
            }

            Array.Clear(tangent);
            committed.CopyTo(trial, 0);
            var yieldNow = YieldStress + Hardening * committed[3];
            if (Mises(sx, sy, tau) <= yieldNow * (1 + 1e-12))
            {
                stress[0] = sx;
                stress[1] = sy;
                tangent[0, 0] = tangent[1, 1] = c;
                tangent[0, 1] = tangent[1, 0] = c * Poisson;
                for (var k = 0; k < tau.Length; k++)
                {
                    var i = shearSlots[k].Strain;
                    stress[i] = tau[k];
                    tangent[i, i] = g;
                }

                return;
            }

            // Componentes desacopladas: p = (σx + σy)/2, q = (σx − σy)/2 e os τ, com fatores de retorno próprios.
            double p = (sx + sy) / 2, q = (sx - sy) / 2;
            double a1 = Modulus / (3 * (1 - Poisson)), a2 = 2 * g;
            double Yield(double gamma, ReadOnlySpan<double> tau)
            {
                var pp = p / (1 + a1 * gamma);
                var qq = q / (1 + a2 * gamma);
                var mises = Mises(pp + qq, pp - qq, tau, 1 + a2 * gamma);
                // Encruamento: Δε̄p = (2/3)·Δγ·σ̄ (Simo e Taylor, com P acima).
                return mises - yieldNow - Hardening * 2.0 / 3 * gamma * mises;
            }

            double lo = 0, hi = 1e-12;
            // Busca do intervalo com limite: f(Δγ) decresce de f(0) > 0 até negativo para Δγ grande; se não cruzar
            // em 2²⁰⁰ vezes o ponto de partida, os parâmetros são inválidos (resistência não positiva, NaN).
            for (var doubling = 0; Yield(hi, tau) > 0; doubling++)
            {
                if (doubling > 1000 || !double.IsFinite(hi))
                {
                    throw new InvalidOperationException("O retorno à superfície de von Mises da camada não achou raiz: confira a resistência e o encruamento do material.").With("CAMADAS_VON_MISES_SEM_RAIZ");
                }

                hi *= 2;
            }

            for (var i = 0; i < 100; i++)
            {
                var mid = (lo + hi) / 2;
                if (mid == lo || mid == hi)
                {
                    break; // precisão da máquina: as voltas seguintes não mudam nada
                }

                if (Yield(mid, tau) > 0)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            var gm = (lo + hi) / 2;
            var p1 = p / (1 + a1 * gm);
            var q1 = q / (1 + a2 * gm);
            stress[0] = p1 + q1;
            stress[1] = p1 - q1;
            for (var k = 0; k < tau.Length; k++)
            {
                tau[k] /= 1 + a2 * gm;
                stress[shearSlots[k].Strain] = tau[k];
            }

            // Fluxo Δεp = Δγ·P·σ, com P = (1/3)·[2 −1; −1 2] no plano e 2 em cada cortante (de engenharia).
            Span<double> flow = stackalloc double[m];
            flow[0] = (2 * stress[0] - stress[1]) / 3;
            flow[1] = (2 * stress[1] - stress[0]) / 3;
            foreach (var (i, _) in shearSlots)
            {
                flow[i] = 2 * stress[i];
            }

            trial[0] = committed[0] + gm * flow[0];
            trial[1] = committed[1] + gm * flow[1];
            foreach (var (i, slot) in shearSlots)
            {
                trial[slot] = committed[slot] + gm * flow[i];
            }

            // Acréscimo equivalente √(2/3·Δεp:Δεp) = (2/3)·Δγ·σ̄, com Δεz = −(Δεx + Δεy) (fluxo sem variação de volume).
            var equivalent = Mises(stress[0], stress[1], tau);
            trial[3] = committed[3] + 2.0 / 3 * gm * equivalent;

            // Tangente consistente: Ξ = (C⁻¹ + Δγ·P)⁻¹ e D = Ξ − (Ξ·n)(Ξ·n)ᵀ/(nᵀ·Ξ·n + β), com n = P·σ e, com o
            // encruamento, β = (4/9)·σ̄²·H/(1 − (2/3)·H·Δγ) (linearização da consistência com κ = fy + H·ε̄p).
            double c00 = 1 / Modulus + 2 * gm / 3, c01 = -Poisson / Modulus - gm / 3;
            var det = c00 * c00 - c01 * c01;
            var xi = tangent;
            xi[0, 0] = xi[1, 1] = c00 / det;
            xi[0, 1] = xi[1, 0] = -c01 / det;
            foreach (var (i, _) in shearSlots)
            {
                xi[i, i] = 1 / (1 / g + 2 * gm);
            }

            Span<double> xn = stackalloc double[m];
            var denominator = 4.0 / 9 * equivalent * equivalent * Hardening / (1 - 2.0 / 3 * Hardening * gm);
            for (var i = 0; i < m; i++)
            {
                for (var j = 0; j < m; j++)
                {
                    xn[i] += xi[i, j] * flow[j];
                }

                denominator += flow[i] * xn[i];
            }

            for (var i = 0; i < m; i++)
            {
                for (var j = 0; j < m; j++)
                {
                    xi[i, j] -= xn[i] * xn[j] / denominator;
                }
            }
        }
    }

    /// <summary>Estado: o da lei uniaxial na maior deformação principal (3 valores) e na menor (3 valores).</summary>
    private sealed record PrincipalLayer(UniaxialMaterial Law) : LayerMaterial
    {
        internal override int StateSize => 6;

        private double? _initial;

        internal override LayerMaterial ForLength(double size) => new PrincipalLayer(Law.ForLength(size));

        internal override (double[], double[,]) Update(double[] e, double[] committed, double[] trial)
        {
            var mean = (e[0] + e[1]) / 2;
            var radius = Math.Sqrt((e[0] - e[1]) * (e[0] - e[1]) / 4 + e[2] * e[2] / 4);
            var angle = 0.5 * Math.Atan2(e[2], e[0] - e[1]);
            var (s1, t1, state1) = Law.Evaluate(mean + radius, new FiberState(committed[0], committed[1], committed[2]));
            var (s2, t2, state2) = Law.Evaluate(mean - radius, new FiberState(committed[3], committed[4], committed[5]));
            (trial[0], trial[1], trial[2]) = (state1.A, state1.B, state1.C);
            (trial[3], trial[4], trial[5]) = (state2.A, state2.B, state2.C);
            double c = Math.Cos(angle), s = Math.Sin(angle);
            double[] m1 = { c * c, s * s, s * c };
            double[] m2 = { s * s, c * c, -s * c };
            double[] m12 = { -2 * s * c, 2 * s * c, c * c - s * s };
            // As direções principais giram com a deformação: G = (σ1 − σ2)/(2·(ε1 − ε2)) mantém tensão e deformação
            // coaxiais.
            var shear = radius > 1e-14 ? (s1 - s2) / (4 * radius) : (t1 + t2) / 4;
            _initial ??= Law.Evaluate(0, default).Tangent;
            var d = Outer(t1, m1, m1);
            var d2 = Outer(t2, m2, m2);
            var d3 = Outer(shear, m12, m12);
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++)
                {
                    d[i, j] += d2[i, j] + d3[i, j];
                }
            }

            var stress = new[] { s1 * c * c + s2 * s * s, s1 * s * s + s2 * c * c, (s1 - s2) * s * c };
            // Fissurado nas duas direções, o termo de giro das direções principais se anula e o cisalhamento no plano
            // fica sem rigidez: a tangente recebe 1% do módulo de cisalhamento do concreto íntegro, nas direções
            // principais (não muda as tensões nem o equilíbrio convergido; só evita a matriz singular).
            if (shear < ShearFloor * _initial.Value / 2)
            {
                var extra = Outer(ShearFloor * _initial.Value / 2 - shear, m12, m12);
                for (var i = 0; i < 3; i++)
                {
                    for (var j = 0; j < 3; j++)
                    {
                        d[i, j] += extra[i, j];
                    }
                }
            }

            return (stress, d);
        }

        private const double ShearFloor = 0.01;
    }

    /// <summary>Estado: o da lei uniaxial da barra.</summary>
    private sealed record BarLayer(UniaxialMaterial Law, double Angle) : LayerMaterial
    {
        internal override int StateSize => 3;

        internal override LayerMaterial Rotated(double angle) => this with { Angle = Angle + angle };

        internal override (double[], double[,]) Update(double[] e, double[] committed, double[] trial)
        {
            double c = Math.Cos(Angle), s = Math.Sin(Angle);
            double[] m = { c * c, s * s, s * c };
            var (stress, tangent, state) = Law.Evaluate(
                e[0] * m[0] + e[1] * m[1] + e[2] * m[2], new FiberState(committed[0], committed[1], committed[2]));
            (trial[0], trial[1], trial[2]) = (state.A, state.B, state.C);
            return (new[] { stress * m[0], stress * m[1], stress * m[2] }, Outer(tangent, m, m));
        }
    }
}

/// <summary>Camada de uma casca: cota do meio da camada (z local a partir do plano médio), espessura e material.</summary>
public sealed record ShellLayer(double Z, double Thickness, LayerMaterial Material);

/// <summary>Seção de casca em camadas.</summary>
public sealed record LayeredSection(IReadOnlyList<ShellLayer> Layers)
{
    /// <summary>
    /// Resistência ao cortante transversal por unidade de comprimento (força/comprimento); zero = cortante elástico.
    /// Quando a resultante √(Qx² + Qy²) chega a esse valor num ponto, o cortante deixa de crescer ali: é o que
    /// limita a força que a laje passa ao pilar (punção) ou à linha de apoio. O valor vem da verificação da norma
    /// (por exemplo, a tensão resistente da ABNT NBR 6118:2023, item 19.5, vezes a altura útil). Em quadriláteros e triângulos.
    /// </summary>
    public double ShearStrength { get; init; }

    /// <summary>Fração da resistência ao cortante que resta depois da ruptura (1 = patamar dúctil).</summary>
    public double ShearResidual { get; init; } = 1;

    /// <summary>
    /// Distorção plástica de cortante ao longo da qual a resistência cai até o valor residual (ruptura frágil
    /// progressiva). Só importa com <see cref="ShearResidual"/> menor que 1.
    /// </summary>
    public double ShearSofteningDistortion { get; init; }

    /// <summary>
    /// Energia de ruptura por cortante por unidade de comprimento da linha de ruptura (força·comprimento/comprimento,
    /// kN·m/m). Com valor positivo, a distorção de amolecimento de cada elemento passa a 2·G/(v_R·h), com h o tamanho
    /// do elemento, de modo que a energia gasta na queda da resistência não depende da malha (faixa de fissuração
    /// aplicada ao cortante). Substitui <see cref="ShearSofteningDistortion"/>; só importa com
    /// <see cref="ShearResidual"/> menor que 1.
    /// </summary>
    public double ShearFractureEnergy { get; init; }

    /// <summary>
    /// Resistência à punção por unidade de comprimento, para <see cref="ShearStrength"/>: v_R = τ_Rd1·d, com
    /// τ_Rd1 = 0,13·(1 + √(20/d))·(100·ρ·fck)^(1/3) + 0,10·σcp (MPa; d em cm), a tensão resistente de cálculo na
    /// superfície crítica C' de laje sem armadura de punção (ABNT NBR 6118:2014, item 19.5.3.2; expressão citada de
    /// memória, conferir na norma). Unidades do modelo (kN e m): <paramref name="effectiveDepth"/> em m,
    /// <paramref name="fck"/> e <paramref name="prestressCompression"/> em kPa; devolve kN/m.
    /// </summary>
    /// <param name="reinforcementRatio">Taxa de armadura de flexão ρ = √(ρx·ρy) junto ao pilar.</param>
    public static double PunchingStrength(double effectiveDepth, double reinforcementRatio, double fck, double prestressCompression = 0)
    {
        if (effectiveDepth <= 0 || reinforcementRatio <= 0 || fck <= 0)
        {
            throw new ArgumentException("Altura útil, taxa de armadura e fck positivos.");
        }

        var depthCm = 100 * effectiveDepth;
        var stress = 0.13 * (1 + Math.Sqrt(20 / depthCm)) * Math.Cbrt(100 * reinforcementRatio * fck / 1000) + 0.10 * prestressCompression / 1000;
        return 1000 * stress * effectiveDepth;
    }

    /// <summary>Camadas iguais de um só material ao longo da espessura.</summary>
    public static LayeredSection Uniform(double thickness, LayerMaterial material, int layers = 10) => new(
        Enumerable.Range(0, layers).Select(i => new ShellLayer(-thickness / 2 + (i + 0.5) * thickness / layers, thickness / layers, material)).ToList());

    /// <summary>A mesma seção com mais camadas (armaduras).</summary>
    public LayeredSection With(params ShellLayer[] more) => this with { Layers = Layers.Concat(more).ToList() };
}

/// <summary>Opções da análise de cascas em camadas.</summary>
public sealed record LayeredShellOptions
{
    /// <summary>Número de passos em cada trecho do carregamento.</summary>
    public int Steps { get; init; } = 10;

    /// <summary>Nó de controle para o controle de deslocamento; nulo = controle de carga até o fator 1.</summary>
    public Node? ControlNode { get; init; }

    /// <summary>Componente do deslocamento de controle: 0 a 5 = Ux, Uy, Uz, Rx, Ry, Rz.</summary>
    public int ControlComponent { get; init; } = 2;

    public double TargetDisplacement { get; init; }

    /// <summary>
    /// Carregamento cíclico: valores sucessivos do fator de carga (controle de carga) ou do deslocamento de controle
    /// (controle de deslocamento), cada trecho percorrido em <see cref="Steps"/> passos. Nulo = um trecho só, até o
    /// fator 1 ou até <see cref="TargetDisplacement"/>.
    /// </summary>
    public IReadOnlyList<double>? Path { get; init; }

    public double Tolerance { get; init; } = 1e-7;
    public int MaxIterations { get; init; } = 60;

    /// <summary>
    /// Quantas vezes um passo que não converge pode ser dividido ao meio (padrão 6, até 1/64 do passo). Menos divisões
    /// declaram a não convergência mais cedo, para quem só precisa saber se a carga é alcançada.
    /// </summary>
    public int MaxHalvings { get; init; } = 6;

    /// <summary>Encerra no primeiro trecho convergido em que a maior deformação plástica passa deste valor (padrão: sem limite).</summary>
    public double StopAtPlasticStrain { get; init; } = double.PositiveInfinity;

    /// <summary>
    /// Pivô nulo da tangente relativo à própria linha (padrão: ao maior coeficiente da matriz). Use em malhas com elos
    /// ou molas muito rígidos ao lado de cascas que plastificam, sobretudo com o controle de deslocamento: o teste pela
    /// matriz declara colapso quando a flexão da casca plastificada fica abaixo de 10⁻¹¹ do elo. Com controle de carga,
    /// o colapso de verdade passa a aparecer como não convergência, depois das divisões do passo (mais lento).
    /// </summary>
    public bool PivotPerRow { get; init; }

    /// <summary>
    /// Passo que não converge (ou tangente singular) encerra a análise devolvendo os passos já convergidos, em vez de
    /// lançar a exceção; útil para traçar a curva até o colapso. Se nem o primeiro passo convergir, lança.
    /// </summary>
    public bool StopAtFailure { get; init; }
}

/// <summary>Estado convergido de um passo da análise de cascas em camadas.</summary>
public sealed record LayeredShellStep(
    double LoadFactor,
    IReadOnlyDictionary<int, NodeDisplacement> Displacements,
    IReadOnlyDictionary<int, SupportReaction> Reactions,
    IReadOnlyDictionary<int, ShellForces> Shells)
{
    /// <summary>
    /// Maior deformação plástica equivalente acumulada de cada casca em camadas (entre camadas e pontos de integração),
    /// ε̄p = Σ√(2/3·Δεp:Δεp); só as camadas de <see cref="LayerMaterial.VonMises"/> plastificam. É a grandeza do limite
    /// de 5% da EN 1993-1-5, anexo C.8, para ligações por elementos finitos.
    /// </summary>
    public IReadOnlyDictionary<int, double> PlasticStrain { get; init; } = new Dictionary<int, double>();

    /// <summary>Maior tensão de von Mises (kPa) de cada casca em camadas, entre camadas e pontos de integração.</summary>
    public IReadOnlyDictionary<int, double> VonMises { get; init; } = new Dictionary<int, double>();

    /// <summary>
    /// Cortante que atravessa um contorno fechado no plano da laje (perímetro de controle da punção, ABNT NBR
    /// 6118:2023, item 19.5), como <see cref="AnalysisResult.ShearAcrossPerimeter"/>, com os cortantes de cada nó
    /// tomados como a média dos cortantes dos quadriláteros vizinhos neste passo (já com a fissuração e a plastificação
    /// das camadas). A força total que atravessa o contorno é fixada pelo equilíbrio e não depende da malha; serve para
    /// verificar a punção ao longo da análise não linear sem depender do cortante pontual junto ao pilar.
    /// </summary>
    public (double Total, double MaxPerLength, double Length) ShearAcrossPerimeter(
        StructuralModel model, IReadOnlyList<Vector3> polygon, double step, IEnumerable<ShellElement>? shells = null)
    {
        var quads = (shells ?? model.Shells).Where(e => !e.IsTriangle).ToList();
        var sums = new Dictionary<int, (double Qx, double Qy, int Count)>();
        foreach (var e in quads)
        {
            var (ax, ay, az, _) = e.LocalAxes();
            var (cx, cy) = AnalysisResult.CommonAxes(az);
            var f = Shells[e.Id];
            // Cortante local (Qx em x local, Qy em y local) para os eixos comuns.
            var gx = ax * f.Qx + ay * f.Qy;
            double qx = Vector3.Dot(gx, cx), qy = Vector3.Dot(gx, cy);
            foreach (var n in e.Nodes)
            {
                var (sx, sy, c) = sums.GetValueOrDefault(n.Id);
                sums[n.Id] = (sx + qx, sy + qy, c + 1);
            }
        }

        return AnalysisResult.PerimeterShear(polygon, step, quads,
            (_, n) => sums.TryGetValue(n.Id, out var v) ? (v.Qx / v.Count, v.Qy / v.Count) : default);
    }
}

/// <summary>
/// Não linearidade do material em cascas: seção em camadas, cada uma em estado plano de tensões e com história (aço
/// com plastificação, concreto com fissuração e amolecimento, armadura distribuída), integrada nos pontos de Gauss do
/// quadrilátero ou no centro do triângulo, e cortante transversal com resistência limitada. Parte-se
/// do modelo linear completo (barras, sólidos, molas e restrições entre nós continuam elásticos) e soma-se, em cada
/// casca com seção em camadas, a diferença entre a resposta das camadas e a do material homogêneo. Com camadas
/// elásticas iguais ao material do elemento, o resultado é o da análise linear. Deslocamentos pequenos; carga e
/// descarga. Referências: Cook, Malkus e Plesha, 3ª ed., cap. 17; Owen e Hinton, Finite Elements in Plasticity,
/// cap. 9 (placas em camadas).
/// </summary>
public static class LayeredShellAnalysis
{
    private const int Dof = 6;

    public static IReadOnlyList<LayeredShellStep> Run(
        StructuralModel model,
        LoadCase loadCase,
        IReadOnlyDictionary<ShellElement, LayeredSection> sections,
        LayeredShellOptions? options = null)
    {
        using var scope = AnalysisScope.Enter("cascas em camadas");
        return RunCore(model, loadCase, sections, options);
    }

    /// <summary>
    /// A mesma análise, com cancelamento e progresso: <paramref name="cancellationToken"/> é conferido entre passos e
    /// iterações (interrompe com <see cref="OperationCanceledException"/>) e <paramref name="progress"/> recebe o
    /// andamento (<see cref="AnalysisProgress"/>). O resultado é o mesmo da outra sobrecarga.
    /// </summary>
    public static IReadOnlyList<LayeredShellStep> Run(
        StructuralModel model,
        LoadCase loadCase,
        IReadOnlyDictionary<ShellElement, LayeredSection> sections,
        CancellationToken cancellationToken,
        IProgress<AnalysisProgress>? progress = null,
        LayeredShellOptions? options = null)
    {
        using var scope = AnalysisScope.Enter("cascas em camadas", cancellationToken, progress);
        return RunCore(model, loadCase, sections, options);
    }

    private static IReadOnlyList<LayeredShellStep> RunCore(
        StructuralModel model, LoadCase loadCase, IReadOnlyDictionary<ShellElement, LayeredSection> sections, LayeredShellOptions? options = null)
    {
        options ??= new LayeredShellOptions();
        if (model.Supports.Any(s => s.Axes is not null))
        {
            throw new NotSupportedException("A análise de cascas em camadas não aceita apoios inclinados.");
        }

        if (loadCase.SupportDisplacements.Any(d => d.Values.Any(v => v != 0)))
        {
            throw new NotSupportedException("A análise de cascas em camadas não aceita recalques impostos.");
        }

        // A rigidez elástica da malha é a mesma em todos os passos: montada e conferida uma vez.
        var shared = new LinearStaticAnalysis.FactorCache();
        LinearStaticAnalysis.SolveOptions Options(double[]? imposed) => new() { AssembleOnly = imposed is null, Imposed = imposed, Shared = shared };
        LinearStaticAnalysis.RunOnce(model, loadCase, Options(null), out var snapshot);
        var k = snapshot.Stiffness;
        var load = snapshot.ReducedLoad;
        var n = load.Length;
        var part = new LayeredPart(sections, snapshot);
        var q = new double[n];
        var homogeneous = new LoadCase(loadCase.Name);
        var fixedState = LinearStaticAnalysis.RunOnce(model, loadCase, Options(new double[n]), out _);

        var control = -1;
        if (options.ControlNode is { } controlNode)
        {
            var row = NonlinearLinkAnalysis.Row(snapshot, NonlinearLinkAnalysis.Positions(snapshot), controlNode, options.ControlComponent);
            if (row.Count != 1 || Math.Abs(row[0].Coefficient - 1) > 1e-12)
            {
                throw new ArgumentException("O deslocamento de controle está impedido por apoio ou depende de outros nós por uma restrição.");
            }

            control = row[0].Q;
        }

        var scale = Math.Max(load.Max(Math.Abs), double.Epsilon);
        var results = new List<LayeredShellStep>();
        var lambda = 0.0;
        var origin = 0.0;
        var path = options.Path ?? new[] { control < 0 ? 1.0 : options.TargetDisplacement };
        // Ordem de eliminação da tangente anterior: a malha é a mesma em toda a análise, só os coeficientes mudam.
        Cholesky? like = null;
        // Verdadeiro quando o último TryStep refez a tangente em toda iteração (já foi um Newton completo).
        var everyIterationRefreshed = false;
        // Um passo até o alvo (fator de carga ou deslocamento de controle) por Newton; falso se não convergir.
        bool TryStep(double target, bool modified)
        {
            // Com controle de deslocamento, a tolerância vem do fator do início do passo: medida pelo fator corrente, um
            // fator que dispara (λ = 10⁵ num patamar) afrouxaria o critério na mesma proporção e o passo seria aceito.
            var start = lambda;
            // Newton modificado: a fatoração da tangente (o grosso do custo) é reaproveitada enquanto o resíduo cair a
            // menos de 30% da iteração anterior; senão a tangente é refeita. Com modified falso, Newton completo (Bathe, Finite Element Procedures, 2ª ed., 8.4.1).
            Func<double[], double[]>? solve = null;
            double[]? byLoad = null;
            var previous = double.MaxValue;
            var best = double.MaxValue;
            var stalled = 0;
            everyIterationRefreshed = true;
            for (var iteration = 1; iteration <= options.MaxIterations; iteration++)
            {
                AnalysisScope.Check();
                var residual = k.Multiply(q);
                for (var i = 0; i < n; i++)
                {
                    residual[i] = lambda * load[i] - residual[i];
                }

                part.Evaluate(q);
                part.SubtractForces(residual);
                var controlError = control < 0 ? 0.0 : target - q[control];
                if (iteration > 1 && residual.Max(Math.Abs) <= options.Tolerance * Math.Max(Math.Abs(control < 0 || start == 0 ? lambda : start) * scale, 1e-3 * part.MaxForce)
                    && Math.Abs(controlError) <= 1e-10 * Math.Max(1e-12, Math.Abs(target)))
                {
                    return true;
                }

                var norm = residual.Max(Math.Abs);
                // Newton que não melhora o melhor resíduo em 8 iterações seguidas diverge ou oscila: desiste já e deixa o
                // passo ser dividido, em vez de gastar as 60 iterações (cada uma com uma fatoração) em cada nível.
                stalled = norm < best ? 0 : stalled + 1;
                best = Math.Min(best, norm);
                if (stalled >= 8)
                {
                    return false;
                }

                var refresh = !modified || solve is null || norm > 0.3 * previous;
                everyIterationRefreshed &= refresh;
                previous = norm;
                double[] delta;
                try
                {
                    if (refresh)
                    {
                        var tangent = new SparseMatrix(n);
                        for (var i = 0; i < n; i++)
                        {
                            foreach (var (j, value) in k.Row(i))
                            {
                                tangent[i, j] = value;
                            }
                        }

                        part.AddTangent(tangent);
                        // Tangente positiva definida (até o pico): fatoração esparsa; a em perfil fica para a indefinida e
                        // para acusar a singular.
                        var sparse = Cholesky.TryFactor(tangent, out _, 1e-11, like);
                        like = sparse ?? like;
                        solve = sparse is null ? SkylineLdl.Factor(tangent, perRow: options.PivotPerRow).Solve : sparse.Solve;
                        byLoad = null;
                    }

                    var byResidual = solve!(residual);
                    if (control < 0)
                    {
                        delta = byResidual;
                    }
                    else
                    {
                        byLoad ??= solve!(load);
                        // Grau de controle que o carregamento não desloca (desligado, fora do plano da carga): a divisão
                        // daria um fator de carga sem sentido. Erro de entrada, não de convergência.
                        if (!(Math.Abs(byLoad[control]) > 1e-12 * byLoad.Max(Math.Abs)))
                        {
                            throw new ArgumentException("O carregamento não desloca o grau de liberdade de controle: escolha outro nó ou componente para o controle por deslocamento.");
                        }

                        var change = (controlError - byResidual[control]) / byLoad[control];
                        lambda += change;
                        delta = byResidual.Select((x, i) => x + change * byLoad[i]).ToArray();
                    }
                }
                catch (InvalidOperationException)
                {
                    throw new InvalidOperationException(
                        $"A rigidez tangente ficou singular no fator de carga {lambda:G4}: a estrutura chegou à carga de colapso. Use o controle de deslocamento.").With("CAMADAS_COLAPSO", ("fator", lambda));
                }

                for (var i = 0; i < n; i++)
                {
                    q[i] += delta[i];
                }
            }

            return false;
        }

        // Passo que não converge é dividido ao meio (até 2^MaxHalvings partes), voltando ao estado do início dele.
        var stopped = false;
        void Advance(double from, double to, int depth, int step)
        {
            var savedQ = (double[])q.Clone();
            var savedLambda = lambda;
            if (control < 0)
            {
                lambda = to;
            }

            // O Newton modificado pode se perder num patamar plástico: antes de dividir o passo, ele é refeito com a
            // tangente nova em toda iteração.
            var converged = TryStep(to, modified: true);
            if (!converged && !everyIterationRefreshed)
            {
                savedQ.CopyTo(q, 0);
                lambda = control < 0 ? to : savedLambda;
                converged = TryStep(to, modified: false);
            }

            if (converged)
            {
                part.Commit();
                stopped = part.PlasticStrains.Values.DefaultIfEmpty(0).Max() > options.StopAtPlasticStrain;
                return;
            }

            if (depth >= options.MaxHalvings)
            {
                throw new InvalidOperationException(
                    $"A análise de cascas em camadas não convergiu no passo {step} de {options.Steps} (fator de carga {lambda:G4}).").With("CAMADAS_NAO_CONVERGIU", ("passo", step), ("passos", options.Steps), ("fator", lambda));
            }

            savedQ.CopyTo(q, 0);
            lambda = savedLambda;
            var middle = (from + to) / 2;
            Advance(from, middle, depth + 1, step);
            if (!stopped)
            {
                Advance(middle, to, depth + 1, step);
            }
        }

        foreach (var destination in path)
        {
            for (var step = 1; step <= options.Steps; step++)
            {
                AnalysisScope.Step(step - 1, options.Steps);
                var target = origin + (destination - origin) * step / options.Steps;
                try
                {
                    Advance(origin + (destination - origin) * (step - 1) / options.Steps, target, 0, step);
                }
                catch (InvalidOperationException) when (options.StopAtFailure && results.Count > 0)
                {
                    return results;
                }

                var deformed = LinearStaticAnalysis.RunOnce(model, homogeneous, Options((double[])q.Clone()), out _);
                var extra = new Dictionary<int, double[]>();
                part.AddNodeForces(extra);
                var factor = lambda;
                var reactions = model.Supports.ToDictionary(s => s.Node.Id, s =>
                {
                    var a = deformed.Reaction(s.Node.Id);
                    var b = fixedState.Reaction(s.Node.Id);
                    var e = extra.GetValueOrDefault(s.Node.Id) ?? new double[6];
                    double R(int c, double linear) => linear + (s.Fixes[c] ? e[c] : 0);
                    return new SupportReaction(
                        s.Node.Id,
                        R(0, a.Fx + factor * b.Fx), R(1, a.Fy + factor * b.Fy), R(2, a.Fz + factor * b.Fz),
                        R(3, a.Mx + factor * b.Mx), R(4, a.My + factor * b.My), R(5, a.Mz + factor * b.Mz));
                });
                var shells = model.Shells.ToDictionary(sh => sh.Id, sh => part.Forces(sh.Id) ?? Sum(deformed.Shell(sh.Id), fixedState.Shell(sh.Id), factor));
                results.Add(new LayeredShellStep(
                    lambda, model.Nodes.ToDictionary(node => node.Id, node => deformed.Displacement(node.Id)), reactions, shells)
                {
                    PlasticStrain = part.PlasticStrains,
                    VonMises = part.VonMises,
                });
                if (stopped)
                {
                    return results;
                }
            }

            origin = destination;
        }

        return results;
    }

    private static ShellForces Sum(ShellForces a, ShellForces b, double factor) => new(
        a.ShellId, a.Nx + factor * b.Nx, a.Ny + factor * b.Ny, a.Nxy + factor * b.Nxy, a.Mx + factor * b.Mx, a.My + factor * b.My,
        a.Mxy + factor * b.Mxy, a.Qx + factor * b.Qx, a.Qy + factor * b.Qy);
}
