namespace Reacao.Codes.Concrete.Beams;

/// <summary>Rigidez equivalente de viga fissurada. EI em kN·m², inércias em m⁴, momentos em kN·m.</summary>
/// <param name="EI">(EI)eq,t0 da fórmula de Branson, limitada a Ecs·Ic.</param>
/// <param name="Mr">Momento de fissuração.</param>
/// <param name="Ic">Inércia da seção bruta.</param>
/// <param name="III">Inércia no estádio II.</param>
/// <param name="XII">Linha neutra no estádio II, medida da borda comprimida.</param>
public sealed record EquivalentStiffness(double EI, double Mr, double Ic, double III, double XII)
{
    /// <summary>Ma ≤ Mr: a seção não fissura e vale Ecs·Ic.</summary>
    public bool Uncracked { get; init; }
}

/// <summary>
/// Flecha de viga retangular de concreto armado pela ABNT NBR 6118:2023: momento de fissuração (17.3.1, α = 1,5 e
/// fct,m), rigidez equivalente de Branson com estádio II em αe = Es/Ecs (17.3.2.1.1) e fator da flecha diferida αf
/// (17.3.2.1.2). Unidades kN e m; Es = 210 GPa.
/// T e L pelo <see cref="TeeStiffness"/> (α = 1,2). shortcut: barras nervuradas; seção I fica de fora.
/// </summary>
public static class BeamDeflection
{
    private const double Es = 210e6;

    /// <param name="ecs">Módulo secante Ecs, kN/m² (no catálogo: <c>Concrete.SecantModulus</c>).</param>
    /// <param name="ma">Momento de serviço na seção crítica (valor absoluto).</param>
    /// <param name="cracking">Fração do momento de fissuração Mr que vale na conta, de 0 a 1 (retração impedida e cargas de obra).</param>
    public static EquivalentStiffness Stiffness(double bw, double h, double d, double As, double ma,
        ConcreteDesignParameters concrete, double ecs, double asCompression = 0, double dCompression = 0, double cracking = 1)
    {
        if (!(bw > 0 && h > 0 && d > 0 && d < h && As > 0 && ecs > 0))
            throw new ArgumentException("Exige bw, h, As e Ecs maiores que zero e d < h.");
        var fctm = concrete.Fctm;
        var ic = bw * h * h * h / 12;
        var mr = cracking * 1.5 * fctm * ic / (h / 2);

        // Estádio II: momento estático nulo em torno da linha neutra, b·x²/2 + αe·As'·(x − d') − αe·As·(d − x) = 0.
        var ae = Es / ecs;
        var b1 = ae * (As + asCompression);
        var c0 = -ae * (As * d + asCompression * dCompression);
        var x = (-b1 + Math.Sqrt(b1 * b1 - 4 * (bw / 2) * c0)) / bw;
        var iII = bw * x * x * x / 3 + ae * As * (d - x) * (d - x) + ae * asCompression * (x - dCompression) * (x - dCompression);

        ma = Math.Abs(ma);
        if (ma <= mr)
            return new EquivalentStiffness(ecs * ic, mr, ic, iII, x) { Uncracked = true };
        var r3 = Math.Pow(mr / ma, 3);
        return new EquivalentStiffness(Math.Min(ecs * (r3 * ic + (1 - r3) * iII), ecs * ic), mr, ic, iII, x);
    }

    /// <summary>
    /// Rigidez equivalente de viga T ou L (17.3.1 com α = 1,2 e 17.3.2.1.1): Ic e o centro de gravidade da seção bruta com a
    /// mesa bf × hf no topo; com a mesa comprimida (momento positivo) o estádio II usa a mesa e, se x passa de hf, a alma
    /// também; com a mesa tracionada (apoio) a parte comprimida é a alma, um retângulo bw. yt vai do centro de gravidade à
    /// borda tracionada.
    /// </summary>
    public static EquivalentStiffness TeeStiffness(double bf, double hf, double bw, double h, double d, double As, double ma,
        ConcreteDesignParameters concrete, double ecs, bool flangeCompressed, double cracking = 1)
    {
        if (!(bf >= bw && hf > 0 && hf < h && bw > 0 && d > 0 && d < h && As > 0 && ecs > 0))
            throw new ArgumentException("Exige bf ≥ bw > 0, 0 < hf < h, As e Ecs maiores que zero e d < h.");
        var (aFlange, aWeb) = (bf * hf, bw * (h - hf));
        var ycg = (aFlange * hf / 2 + aWeb * (hf + (h - hf) / 2)) / (aFlange + aWeb);
        var ic = bf * Math.Pow(hf, 3) / 12 + aFlange * Math.Pow(ycg - hf / 2, 2) + bw * Math.Pow(h - hf, 3) / 12 + aWeb * Math.Pow(hf + (h - hf) / 2 - ycg, 2);
        var mr = cracking * 1.2 * concrete.Fctm * ic / (flangeCompressed ? h - ycg : ycg);

        var aeAs = Es / ecs * As;
        double x, iII;
        var width = flangeCompressed ? bf : bw;
        x = (-aeAs + Math.Sqrt(aeAs * aeAs + 2 * width * aeAs * d)) / width;
        iII = width * x * x * x / 3 + aeAs * (d - x) * (d - x);
        if (flangeCompressed && x > hf)
        {
            // bw·x²/2 + (bf − bw)·hf·(x − hf/2) = αe·As·(d − x)
            var (qa, qb, qc) = (bw / 2, (bf - bw) * hf + aeAs, -((bf - bw) * hf * hf / 2 + aeAs * d));
            x = (-qb + Math.Sqrt(qb * qb - 4 * qa * qc)) / (2 * qa);
            iII = bw * x * x * x / 3 + (bf - bw) * Math.Pow(hf, 3) / 12 + (bf - bw) * hf * Math.Pow(x - hf / 2, 2) + aeAs * (d - x) * (d - x);
        }

        ma = Math.Abs(ma);
        if (ma <= mr)
            return new EquivalentStiffness(ecs * ic, mr, ic, iII, x) { Uncracked = true };
        var r3 = Math.Pow(mr / ma, 3);
        return new EquivalentStiffness(Math.Min(ecs * (r3 * ic + (1 - r3) * iII), ecs * ic), mr, ic, iII, x);
    }

    /// <summary>
    /// Rigidez equivalente ponderada de um vão de viga contínua (17.3.2.1.1, Figura 17.3): trechos de momento negativo
    /// junto aos apoios com comprimentos a1 e a2 (≈ 0,15·ℓ cada) e o de momento positivo no resto, cada um com a sua
    /// armadura e o seu Ma. Um apoio sem momento negativo entra com a = 0.
    /// </summary>
    public static double WeightedStiffness(double length, double eiLeft, double a1, double eiSpan, double eiRight, double a2)
    {
        if (!(length > 0 && a1 >= 0 && a2 >= 0 && a1 + a2 <= length)) throw new ArgumentException("Exige ℓ > 0 e 0 ≤ a1 + a2 ≤ ℓ.");
        return (eiLeft * a1 + eiSpan * (length - a1 - a2) + eiRight * a2) / length;
    }

    /// <summary>ξ(t) da flecha diferida: 0,68·0,996^t·t^0,32 até 70 meses e 2 acima (17.3.2.1.2), t em meses.</summary>
    public static double Xi(double months) =>
        months > 70 ? 2.0 : 0.68 * Math.Pow(0.996, months) * Math.Pow(months, 0.32);

    /// <summary>
    /// Fator αf = Δξ/(1 + 50·ρ'), com Δξ = ξ(t) − ξ(t0) e ρ' = As'/(b·d). A flecha total é a imediata vezes (1 + αf).
    /// </summary>
    /// <param name="t0Months">Idade, em meses, na aplicação da carga de longa duração.</param>
    /// <param name="tMonths">Idade em que se quer a flecha; o padrão é o tempo infinito.</param>
    public static double CreepFactor(double t0Months, double rhoCompression = 0, double tMonths = double.PositiveInfinity)
    {
        if (!(t0Months >= 0 && tMonths >= t0Months)) throw new ArgumentException("Exige 0 ≤ t0 ≤ t.");
        return (Xi(tMonths) - Xi(t0Months)) / (1 + 50 * rhoCompression);
    }

    /// <summary>
    /// Contraflecha para a flecha total caber no limite, m, em múltiplos de 5 mm e até ℓ/350 (Tabela 13.3, nota: sozinha, ela não
    /// pode desviar a peça do plano mais que isso); 0 quando a flecha já cabe. Não reduz a flecha depois da parede.
    /// </summary>
    public static double Camber(double total, double allowed, double span) => total <= allowed ? 0
        : Math.Min(Math.Min(Math.Ceiling((total - allowed) / 0.005 - 1e-6) * 0.005, Math.Floor(span / 350 * 1000 + 1e-6) / 1000), total);
}
