using Reacao.Codes.Concrete.Beams;

namespace Reacao.Codes.Concrete.Detailing;

/// <summary>Ponto da envoltória de cálculo da viga: maior momento positivo (≥ 0), menor negativo (≤ 0) e maior |V|.</summary>
/// <param name="VPulled">Maior |V| com a seção toda tracionada, onde Vc = 0 (<see cref="BeamShear.FullTension"/>).</param>
/// <param name="Pull">Maior força normal de tração, kN (≥ 0).</param>
/// <param name="BottomPull">O que a tração acrescenta ao momento das barras de baixo, kN·m: My + N·(h/2 − 0,1·d) no lugar de My, com z = 0,9·d (17.2.2).</param>
/// <param name="TopPull">O mesmo nas barras de cima, sobre |MNegative|.</param>
public sealed record BeamEnvelopePoint(double X, double MPositive, double MNegative, double V, double VPulled = 0, double Pull = 0, double BottomPull = 0, double TopPull = 0)
{
    /// <summary>Maior cortante que aperta a viga contra o apoio, se ele estiver no início (V &gt; 0) ou no fim dela (V &lt; 0), kN (≥ 0); nulo = <see cref="V"/>.</summary>
    public (double Start, double End)? Bearing { get; init; }

    /// <summary>Momento que pede as barras de baixo, com a parte da tração normal.</summary>
    internal double Bottom => MPositive + BottomPull;

    /// <summary>Momento que pede as barras de cima (≥ 0), com a parte da tração normal.</summary>
    internal double Top => -MNegative + TopPull;
}

/// <summary>Barras longitudinais adotadas numa face: quantidade e diâmetro (m).</summary>
public sealed record AdoptedBars(int Count, double Diameter)
{
    public double Area => Count * Math.PI * Diameter * Diameter / 4;

    public override string ToString() => new ChosenBars(Count, Diameter, 1).ToString();
}

/// <summary>Estribo adotado: diâmetro, espaçamento (m) e número de ramos.</summary>
public sealed record AdoptedStirrups(double Diameter, double Spacing, int Legs = 2)
{
    /// <summary>Asw/s, m²/m.</summary>
    public double AreaPerLength => Legs * Math.PI * Diameter * Diameter / 4 / Spacing;

    public override string ToString() => $"φ {Diameter * 1000:0.#} c/ {Spacing * 100:0.#}";
}

/// <summary>
/// Aço de torção da viga (17.5.1.6 e 17.7.1.2), que se soma ao da cortante e ao da flexão: estribo por ramo (m²/m) e a parte
/// de Asl em cada face de cima e de baixo e em cada lateral (m²).
/// </summary>
public readonly record struct TorsionSteel(double A90PerS, double Face, double Side);

/// <summary>
/// Posição de barras iguais na viga: face (inferior ou superior), quantidade, diâmetro, trecho em x (do nó inicial,
/// m), ganchos nas pontas e comprimento desenvolvido de uma barra.
/// </summary>
/// <param name="LegStart">Perna reta depois da dobra no início (0 = ponta de 8φ do gancho); maior quando a barra de cima desce
/// pelo pilar de extremidade para completar a ancoragem.</param>
/// <param name="LegEnd">O mesmo no fim.</param>
public sealed record DetailedBar(string Mark, bool Bottom, int Quantity, double Diameter, double Start, double End, bool HookStart, bool HookEnd,
    double Length, string Role, double LegStart = 0, double LegEnd = 0)
{
    /// <summary>Pino de dobramento das pontas, m: o do gancho (Tabela 9.1) ou o da barra tracionada que dobra no nó de pórtico (18.2.2).</summary>
    public double Bend { get; init; } = BeamDetailing.MandrelDiameter(Diameter);

    public BarMark ToMark() => new(Mark, Diameter, Quantity, Length);
}

/// <summary>Verificação do detalhamento: o que se exige, o que se adotou e o item da norma.</summary>
public sealed record DetailingCheck(string Id, string Title, string Item, double Required, double Provided, string Unit, bool Ok);

/// <summary>Detalhamento da viga: decalagem, barras com cortes e dobras, estribos e as verificações das armaduras adotadas.</summary>
public sealed record BeamDetailingResult(double Shift, IReadOnlyList<DetailedBar> Bars, int StirrupCount, double StirrupLength,
    IReadOnlyList<DetailingCheck> Checks)
{
    /// <summary>Lista de ferros (posições N1, N2… com os estribos por último) para o quantitativo de <see cref="BarSchedule"/>.</summary>
    public IReadOnlyList<BarMark> Schedule(AdoptedStirrups stirrups) =>
        [.. Bars.Select(b => b.ToMark()), new($"N{Bars.Count + 1}", stirrups.Diameter, StirrupCount, StirrupLength),
            .. InnerStirrups.Count > 0 ? [new BarMark($"N{Bars.Count + 3}", stirrups.Diameter, StirrupCount * InnerStirrups.Count, InnerStirrups.Length)] : Array.Empty<BarMark>()];

    /// <summary>Estribos fechados por dentro do de fora em cada posição (4 ramos ou mais): quantos e o comprimento de um, m.</summary>
    public (int Count, double Length) InnerStirrups { get; init; }

    /// <summary>Grampos horizontais nos pilares de extremidade; as barras saem em BeamRebars.</summary>
    public IReadOnlyList<Hairpin> Hairpins { get; init; } = [];

    /// <summary>Ancoragem das barras de baixo em cada apoio extremo com largura conhecida.</summary>
    public IReadOnlyList<EndAnchorage> Anchorages { get; init; } = [];

    public bool Ok => Checks.All(c => c.Ok);
}

/// <summary>
/// Grampos em U deitados num pilar de extremidade, para a força que as barras de baixo não ancoram nele (18.3.2.4): os ramos
/// entram no vão até <paramref name="Reach"/> (m, desde o nó). <paramref name="Climb"/>: quanto cada um ainda pode subir no desenho para
/// desviar de outras barras (m), já descontado do braço dele.
/// </summary>
public sealed record Hairpin(bool AtStart, int Count, double Diameter, double Reach, double Climb);

/// <summary>Ancoragem reta com gancho das barras de baixo num apoio extremo, m: a pedida e a que cabe.</summary>
public sealed record EndAnchorage(bool AtStart, double Needed, double Room);

/// <summary>Pilar (ou viga que apoia) no apoio extremo da viga, medido do nó ao longo do eixo dela: até a face de fora e até a de dentro (m); <paramref name="Beam"/> se é viga.
/// <paramref name="PastTop"/> e <paramref name="PastBottom"/>: quanto as barras de cima e de baixo podem seguir retas depois do nó, dentro
/// da viga alinhada de outra seção (0 = não há, ou elas não cabem na gaiola dela). <paramref name="Beside"/>: concreto do apoio além da
/// lateral da viga, do lado menor, que se soma ao cobrimento do gancho (9.4.2.5). <paramref name="Unknown"/>: a viga descarrega neste nó
/// em outra peça de concreto, mas as barras de baixo não têm onde ancorar nela (largura zero): a ancoragem fica pendente.
/// <paramref name="Ahead"/> e <paramref name="Others"/>: vigas que também acabam no nó, as que põem os grampos antes desta e todas.</summary>
public readonly record struct EndSupport(double Outer, double Inner, bool Beam = false, double PastTop = 0, double PastBottom = 0, double Beside = double.PositiveInfinity, bool Unknown = false, int Ahead = 0, int Others = 0)
{
    /// <summary>Largura do apoio na direção da viga.</summary>
    public double Width => Outer + Inner;
}

/// <summary>
/// Detalhamento de viga de um tramo pela ABNT NBR 6118:2023 a partir das armaduras adotadas (as que quem projeta escolhe
/// ou edita): decalagem a_ℓ do modelo I ou II (17.4.2.2-c e 17.4.2.3-c), cobertura do diagrama de tração com o ponto de corte de cada
/// barra a ℓb,nec do ponto em que ela passa a ser necessária e 10φ do ponto em que deixa de ser (18.3.2.3, Figura
/// 18.3, com Rsd = Md/z e z = 0,9d), barras que chegam aos apoios (18.3.2.4-c: 1/3 ou 1/4 da do vão, no mínimo duas),
/// ganchos em ângulo reto com ponta de 8φ e pino da Tabela 9.1 (9.4.2.3), estribos fechados com ganchos a 135° e ponta
/// de 5φt ≥ 5 cm (9.4.6.1), espaçamento máximo e diâmetro do estribo (18.3.3.2). Aço CA-50.
/// Um tramo por barra do modelo, medido entre os nós. Num apoio extremo com pilar ou em outra viga (startSupport e endSupport de Detail), a barra vai até a face de fora dele menos o cobrimento e a ancoragem é conferida
/// com o trecho reto dentro dele; sem ele, a ponta fica a um cobrimento do nó. crossBottom e crossTop descem a camada
/// de cada face pelo φ da viga que a cruza nos nós (ConcreteMemberDesigner.CrossOffsets). Barras dobradas ficam fora.
/// splitNegatives: a barra de cima necessária nos dois apoios vira uma por apoio quando sobra ao menos essa folga (m) entre
/// as pontas, cada uma com a sua cobertura do diagrama (18.3.2.3); nulo = corrida. fullBottom: nenhuma barra de baixo é cortada.
/// hanger: φ do porta-estribo; com ele, também as duas barras corridas de cima, se mais grossas, viram duas por apoio nessa folga, a partir de
/// 1,50 m, e o trecho do meio fica para o porta-estribo (ConcreteMemberDesigner.Hangers). Nulo = as duas correm sempre.
/// equalWithin: barras cujos comprimentos diferem até isto (m) saem com um corte só, o que cobre todas; as que sobram sozinhas saem aos pares
/// quando a mais curta cresce até três vezes isso.
/// flexure: As pedida em cada face pela flexão, com a normal e a mesa (sem a torção); nulo = só o momento, na alma retangular.
/// vibrator: folga livre para o vibrador entre as barras de cima, m (BarChoice.PerLayer).
/// fireNegatives: TRRF de 90 min ou mais (NBR 15200:2024, 8.2.2) — as negativas cobrem As(0)·(1 − 2,5·x/ℓ) até 0,3·ℓ de cada apoio, com x
/// recuado de ℓb.
/// openings: trechos ao lado de aberturas na alma em que a face, de baixo ou de cima, precisa da área dada (banzos, 21.3).
/// deepTie: tirante da viga-parede, m² (22.4) — nenhuma barra de baixo é cortada e cada apoio ancora o tirante inteiro.
/// runningTop: barras de cima que vão de ponta a ponta (metade na viga-parede contínua, Araújo, v. 4).
/// transverse: estribos pedidos, m²/m pelo número de ramos, no lugar da cortante com torção (suspensão, 18.3.6, e malha da viga-parede).
/// pinDiameters: bitolas dos grampos do apoio extremo (9.4.2.5 e 18.3.2.4), antes das demais; nulo = φ 6,3 a 12,5.
/// torsion: aço de torção somado às faces e aos estribos em todo o vão; as barras das laterais saem em BeamRebars.
/// </summary>
public static class BeamDetailing
{
    private const double Fyk = 500_000;

    public static BeamDetailingResult Detail(double length, double b, double h, double cover, IReadOnlyList<BeamEnvelopePoint> envelope,
        AdoptedBars bottom, AdoptedBars? top, AdoptedStirrups stirrups, ConcreteDesignParameters concrete,
        EndSupport startSupport = default, EndSupport endSupport = default, double crossBottom = 0, double crossTop = 0, double aggregate = 0.019,
        double? strutAngle = null, double? splitNegatives = null, bool fullBottom = false, TorsionSteel torsion = default,
        (double Bottom, double Top)? flexure = null, int? maxLayers = null, double vibrator = 0, bool fireNegatives = false,
        IReadOnlyList<(double From, double To, bool Bottom, double Area)>? openings = null, double deepTie = 0, int runningTop = 2, Func<BeamShearResult, int, double>? transverse = null, double equalWithin = 0, double? hanger = null, IReadOnlyList<double>? pinDiameters = null)
    {
        if (!(length > 0 && b > 0 && h > 0 && cover > 0 && envelope.Count >= 2 && bottom.Count >= 2 && bottom.Diameter > 0 && stirrups.Diameter > 0
              && stirrups.Spacing > 0 && stirrups.Legs >= 2 && (top is null || (top.Count >= 2 && top.Diameter > 0))))
            throw new ArgumentException("Exige vão, seção, cobrimento, envoltória com dois pontos, duas barras ou mais por face e estribo válido.");
        var points = envelope.OrderBy(p => p.X).ToList();
        var fyd = Nbr6118.Fyd(Fyk);
        // Viga que passa por baixo das barras da viga que a cruza nos nós: cada face perde o φ dela em altura útil.
        var d = h - FaceEdge(bottom, b, cover, stirrups.Diameter, aggregate) - crossBottom;
        var z = 0.9 * d;
        var vMax = points.Max(p => Math.Abs(p.V));
        var shear = BeamShear.Design(b, d, vMax, concrete, strutAngle, points.Max(p => p.VPulled));

        // 17.4.2.2-c ou 17.4.2.3-c com estribos verticais: entre 0,5d e d; d se |V| ≤ Vc.
        var shift = BeamShear.Shift(d, vMax, shear.Vc, thetaDeg: strutAngle ?? 45, modelI: strutAngle is null);

        var checks = new List<DetailingCheck>();
        var bars = new List<DetailedBar>();
        var mPosMax = points.Max(p => p.MPositive);
        var mNegMax = -points.Min(p => p.MNegative);
        var mEnds = Math.Max(-points[0].MNegative, -points[^1].MNegative);

        // Face inferior: barras corridas até os apoios (18.3.2.4-c) e as demais cortadas.
        var asPos = flexure?.Bottom ?? Required(b, h, d, cover + stirrups.Diameter + bottom.Diameter / 2, mPosMax, concrete);
        var twisted = torsion.A90PerS > 0;
        asPos += torsion.Face;
        checks.Add(new("AS_INFERIOR", $"Armadura inferior adotada cobre a de flexão (já com a mínima){(twisted ? " e a parte da torção" : "")}", twisted ? "17.2.2, 17.3.5.2 e 17.7.1.2" : "17.2.2 e 17.3.5.2", asPos * 1e4, bottom.Area * 1e4, "cm²",
            bottom.Area >= asPos - 1e-12));
        var toSupports = fullBottom || deepTie > 0 ? bottom.Count : Math.Max(2, (int)Math.Ceiling(bottom.Count * (mEnds > 0.5 * mPosMax ? 0.25 : 1.0 / 3) - 1e-9));

        // Ancoragem nos apoios extremos (18.3.2.4-b e 18.3.2.4.1): Fsd = (a_ℓ/d)·Vd + Nd do próprio apoio mais a parte de Asl da
        // face, com gancho. Trecho reto dentro do pilar: da face de dentro até a ponta, a um cobrimento da face de fora.
        // Na face de dentro vale também a flexão com o diagrama decalado (18.3.2.3), que passa de a_ℓ/d·Vd no apoio curto.
        // Só a cortante que aperta a viga contra o apoio: a que a levanta (a laje rígida no canto do pilar, ou o vento) começa a biela em
        // cima, e quem ancora a_ℓ/d·Vd é a barra de cima, pelo diagrama decalado dela.
        double Tie((BeamEnvelopePoint At, EndSupport Support) e) => Math.Max(deepTie, Math.Max(shift * Math.Abs((e.At == points[0] ? e.At.Bearing?.Start : e.At.Bearing?.End) ?? e.At.V) + e.At.Pull * d, e.Support.Width <= 0 ? 0
            : Shifted(points, e.At == points[0] ? e.Support.Inner : length - e.Support.Inner, shift, p => p.Bottom) / 0.9) / d / fyd) + torsion.Face;
        static double Least(double phi, ConcreteDesignParameters c) => Math.Max(Math.Max(Anchorage.Necessary(phi, c, 0, 1, AnchorageEnd.Hook), MandrelDiameter(phi) / 2 + 5.5 * phi), 0.060);
        double Room(EndSupport support) => support.Width - cover - bottom.Diameter / 2;
        // α das n barras de baixo no apoio: as dos cantos podem ficar a menos de 3φ da lateral (9.4.2.5).
        double Alpha(EndSupport support, int n) => Anchorage.HookAlpha(bottom.Diameter, cover + stirrups.Diameter + support.Beside, n,
            2 * ((n - 1) / PerLayer(bottom.Diameter, b, cover, stirrups.Diameter, aggregate) + 1));
        // Área que a ancoragem disponível mobiliza: a de cada barra na razão entre o trecho reto e α·ℓb (9.4.2.5).
        double Held(double area, double phi, double straight, double alpha = 0.7) => straight < Least(phi, concrete) - 1e-9 ? 0
            : area * Math.Min(1, straight / (alpha * Anchorage.Basic(phi, concrete)));
        var ends = new[] { (At: points[0], Support: startSupport), (At: points[^1], Support: endSupport) };
        // Grampos que completam a força num apoio com n barras do vão chegando a ele: Count 0 = não precisa, nulo = não dá. Vão
        // dentro do gancho das barras, com os ramos emendados no vão por 2·ℓb (9.5.2.2, todas as barras na mesma seção).
        // Sem gancho nem grampo que baste, as barras seguem retas pela viga alinhada de outra seção (PastBottom): ℓb,nec com α = 1 da
        // face de dentro, pelo pilar e além dele.
        double Past((BeamEnvelopePoint At, EndSupport Support) e, int n) => Anchorage.Necessary(bottom.Diameter, concrete, Tie(e), n * bottom.Area / bottom.Count, AnchorageEnd.Straight);
        bool Passes((BeamEnvelopePoint At, EndSupport Support) e, int n) => e.Support is { Width: > 0, PastBottom: > 0 } && Pins(e, n, 0) is null
            && n * bottom.Area / bottom.Count >= Tie(e) - 1e-12 && e.Support.Inner + e.Support.PastBottom >= Past(e, n) - 1e-9;
        // O grampo fica acima das barras de baixo e tem menos braço que elas: conta a força dele vezes (z − subida)/z, com a subida até o
        // centro de cada um (os das vigas do mesmo nó entram alternados) e a que o desenho ainda pode dar para desviar das outras barras.
        var lastLayer = LayerPitch(bottom.Diameter, aggregate) * ((bottom.Count - 1) / PerLayer(bottom.Diameter, b, cover, stirrups.Diameter, aggregate))
            - (h - crossBottom - d - cover - stirrups.Diameter - bottom.Diameter / 2);
        double Lever(EndSupport support, int k, double phi, double climb) => Enumerable.Range(0, k).Average(i => Math.Max(0, 1 - (lastLayer + (bottom.Diameter - phi) / 2
            + (Math.Max(Math.Max(0.02, 0.5 * aggregate), Math.Max(phi, bottom.Diameter)) + phi) * (1 + support.Ahead + i * (1 + support.Others)) + (i + 1) * climb) / z));
        double[] pins = [0.0063, 0.008, 0.010, 0.0125];
        (int Count, double Phi, double Held, double Climb)? Pins((BeamEnvelopePoint At, EndSupport Support) e, int n, double spare)
        {
            double Sum(int k, double phi, double room, double climb = 0) => Held(n * bottom.Area / bottom.Count, bottom.Diameter, room, Alpha(e.Support, n))
                + (k == 0 ? 0 : Lever(e.Support, k, phi, climb) * Held(2 * k * Math.PI * phi * phi / 4, phi, room - Math.Max(bottom.Diameter, top?.Diameter ?? 0.008) + (bottom.Diameter - phi) / 2));
            var room = Room(e.Support);
            if (e.Support.Width <= 0 || Sum(0, 0, room - spare) >= Tie(e) - 1e-12)
                return (0, 0, Sum(0, 0, room), 0);
            // Com o mesmo número de grampos, antes o que aguenta os 5 cm que o desenho pode subir do que o que só aguenta 2 cm.
            // As bitolas pedidas primeiro; as outras só onde nenhuma delas resolve.
            return (from series in new[] { [.. pins.Where(p => pinDiameters?.Any(x => Math.Abs(x - p) < 1e-6) ?? true)], pins }
                from k in Enumerable.Range(1, 3)
                from climb in new[] { 0.05, 0.02 }
                from phi in series
                where b - 2 * (cover + stirrups.Diameter) >= MandrelDiameter(phi) + 2 * phi - 1e-9
                    && k * (phi + Math.Max(0.02, Math.Max(phi, bottom.Diameter))) <= h / 3
                where Sum(k, phi, room - spare, climb) >= Tie(e) - 1e-12
                select ((int, double, double, double)?)(k, phi, Sum(k, phi, room, climb), climb)).FirstOrDefault();
        }

        // Primeiro mais barras do vão até o apoio, com gancho, se assim nenhum grampo é preciso; senão, os grampos com as que já
        // chegam, sem apertar o nó. Com 2 cm de sobra quando cabem, para os ganchos poderem recuar das barras do pilar.
        (toSupports, var spared, _) = (from spare in new[] { 0.02, 0 }
            from n in Enumerable.Range(toSupports, bottom.Count - toSupports + 1)
            let held = ends.Select(e => Pins(e, n, spare)).ToList()
            where held.Zip(ends).All(p => p.First is not null || Passes(p.Second, n))
            select (n, spare, Pins: held.Sum(p => p?.Count ?? 0), Past: held.Count(p => p is null))).OrderBy(x => x.Past).ThenBy(x => x.Pins > 0)
            .ThenBy(x => x.n % 2 == 1 && bottom.Count % 2 == 0) // ímpar no apoio deixa também ímpar o que se corta
            .Select(x => (x.n, x.spare, x.Pins)).FirstOrDefault((ends.Any(e => e.Support.Width > 0) ? bottom.Count : toSupports, 0, 0));
        bars.AddRange(Equal(Face(true, bottom, toSupports, x => Math.Max(Chord(true, x), Shifted(points, x, shift, p => p.Bottom)))));
        foreach (var e in ends)
            if (Passes(e, toSupports))
                RunPast(true, e.At == points[0], e.Support.PastBottom);

        // Face superior: negativas cortadas, duas corridas (porta-estribos); sem negativo, 2 φ 8 construtivas.
        var upper = top ?? new AdoptedBars(2, 0.008);
        var dTop = h - FaceEdge(upper, b, cover, stirrups.Diameter, aggregate, vibrator) - crossTop;
        var asNeg = flexure?.Top ?? (mNegMax > 0 ? Required(b, h, dTop, cover + stirrups.Diameter + bottom.Diameter / 2, mNegMax, concrete) : 0);
        asNeg += torsion.Face;
        if (asNeg > 0)
            checks.Add(new("AS_SUPERIOR", $"Armadura superior adotada cobre a de flexão (já com a mínima){(twisted ? " e a parte da torção" : "")}", twisted ? "17.2.2, 17.3.5.2 e 17.7.1.2" : "17.2.2 e 17.3.5.2", asNeg * 1e4, upper.Area * 1e4, "cm²",
                upper.Area >= asNeg - 1e-12));
        var lbFire = Anchorage.Basic(upper.Diameter, concrete, goodBond: false);
        double Burning(double moment, double x) => x - lbFire is var at && at > 0.3 * length ? 0 : moment * (1 - 2.5 * Math.Max(0, at) / length);
        bars.AddRange(Equal(Face(false, upper, Math.Max(2, runningTop), x => Math.Max(Math.Max(Chord(false, x), Shifted(points, x, shift, p => p.Top)),
            fireNegatives ? Math.Max(Burning(-points[0].MNegative, x), Burning(-points[^1].MNegative, length - x)) : 0))));

        // Negativo no apoio extremo com pilar: a barra de cima vai à face de fora, dobra e desce pelo nó. A ancoragem conta ao
        // longo da barra desde a face de dentro (9.4.2.1 e 9.4.2.5, α = 1), com Fsd = M/z do nó; a perna cabe na altura do nó.
        var goodTop = h - cover - stirrups.Diameter - upper.Diameter / 2 < 0.30;
        var bent = new[] { (AtStart: true, Support: startSupport), (AtStart: false, Support: endSupport) }.Select(e =>
        {
            var m = Shifted(points, e.AtStart ? e.Support.Inner : length - e.Support.Inner, shift, p => p.Top);
            var reaching = bars.Where(x => !x.Bottom && (e.AtStart ? x.HookStart : x.HookEnd)).ToList();
            return (e.AtStart, e.Support, Reaching: reaching, As: m / (0.9 * dTop * fyd) + torsion.Face, Provided: reaching.Sum(x => x.Quantity) * upper.Area / upper.Count, Moment: m);
        }).Where(e => e.Support.Width > 0 && e.Moment > 0 && e.Reaching.Count > 0).ToList();
        // Pino da dobra (18.2.2): o do gancho só onde a barra ancora como gancho (9.4.2.5); a que conta com a perna dobra tracionada. Vale o
        // maior das duas pontas, porque cada posição tem um pino só, até o que cabe no apoio e na altura da viga.
        var pin = MandrelDiameter(upper.Diameter);
        var curves = new Dictionary<bool, DetailingCheck>();
        foreach (var (atStart, support, reaching, asEnd, provided, _) in bent)
        {
            var hooked = Anchorage.Necessary(upper.Diameter, concrete, asEnd, provided, AnchorageEnd.Hook, null, goodTop,
                Anchorage.HookAlpha(upper.Diameter, cover + stirrups.Diameter + support.Beside, reaching.Sum(x => x.Quantity), 2));
            var needed = support.Width - cover - upper.Diameter / 2 >= hooked - 1e-9 ? 0 : FrameBend(upper.Diameter, asEnd / provided,
                (reaching.Sum(x => x.Quantity) - 1) / PerLayer(upper.Diameter, b, cover, stirrups.Diameter, aggregate, vibrator) + 1);
            if (needed <= MandrelDiameter(upper.Diameter) + 1e-9)
                continue;
            var fits = 2 * Math.Min(support.Width - cover - upper.Diameter, h - 2 * cover - 2 * stirrups.Diameter - 8.5 * upper.Diameter - (support.Beam ? crossTop + upper.Diameter / 2 : 0));
            curves[atStart] = new("DOBRA_NO_PORTICO", "Diâmetro do pino da barra de cima que dobra tracionada no apoio de extremidade", "18.2.2", needed, Math.Min(needed, fits), "m", fits >= needed - 1e-9);
            pin = Math.Max(pin, Math.Min(needed, fits));
        }

        var arcTop = Math.PI / 4 * (pin + upper.Diameter);
        var legRoom = h - 2 * cover - 2 * stirrups.Diameter - upper.Diameter / 2 - pin / 2;
        for (var i = 0; i < bars.Count; i++)
            if (!bars[i].Bottom && (bars[i].HookStart || bars[i].HookEnd))
                bars[i] = bars[i] with { Bend = pin, Length = bars[i].Length + ((bars[i].HookStart ? 1 : 0) + (bars[i].HookEnd ? 1 : 0)) * Math.PI / 4 * (pin - bars[i].Bend) };
        foreach (var (atStart, support, _, asEnd, provided, _) in bent)
        {
            var reaching = bars.Where(x => !x.Bottom && (atStart ? x.HookStart : x.HookEnd)).ToList();
            var lbTop = Anchorage.Necessary(upper.Diameter, concrete, asEnd, provided, AnchorageEnd.Straight, goodBond: goodTop);
            // Trecho reto até o começo da dobra: o arco já conta à parte.
            var inside = support.Width - cover - upper.Diameter - pin / 2;
            var leg = Math.Max(8 * upper.Diameter, lbTop - inside - arcTop);
            // Na viga que apoia não há concreto abaixo, como no pilar: desconta também a barra que cruza por cima e a meia barra da ponta.
            var legMost = Math.Max(legRoom - (support.Beam ? crossTop + upper.Diameter / 2 : 0), 8 * upper.Diameter);
            // A dobra não basta e a viga alinhada de outra seção leva a barra: segue reta por ela (9.4.2.5, α = 1 da face de dentro).
            if (leg > legMost + 1e-9 && support.PastTop > 0 && support.Inner + support.PastTop > inside + arcTop + legMost)
            {
                checks.Add(new("ANCORAGEM_APOIO_SUPERIOR", "Ancoragem das barras superiores que seguem retas pela viga alinhada de outra seção",
                    "18.3.2.4.1 e 9.4.2.5", lbTop, support.Inner + support.PastTop, "m", support.Inner + support.PastTop >= lbTop - 1e-9));
                RunPast(false, atStart, support.PastTop);
                continue;
            }

            if (curves.TryGetValue(atStart, out var curve))
                checks.Add(curve);
            checks.Add(new("ANCORAGEM_APOIO_SUPERIOR", "Ancoragem das barras superiores no apoio de extremidade (dobra e desce pelo nó)",
                "18.3.2.4.1 e 9.4.2.5", lbTop, inside + arcTop + legMost, "m", leg <= legMost + 1e-9));
            // Sem altura para ela toda, a verificação acima reprova e a perna desenhada para no cobrimento de baixo.
            leg = Math.Min(leg, legMost);
            if (leg <= 8 * upper.Diameter + 1e-9)
                continue;
            for (var i = 0; i < bars.Count; i++)
                if (reaching.Contains(bars[i]))
                    bars[i] = atStart
                        ? bars[i] with { LegStart = leg, Length = bars[i].Length + leg - 8 * upper.Diameter }
                        : bars[i] with { LegEnd = leg, Length = bars[i].Length + leg - 8 * upper.Diameter };
        }
        for (var i = 0; i < bars.Count; i++)
            bars[i] = bars[i] with { Mark = $"N{i + 1}" };

        // Cada pilar de ponta com a cortante do seu lado, e vale o pior. A ponta sem largura não tem o que comparar: onde a viga segue ou está
        // livre, nada a dizer; onde ela descarrega em outra peça, sai reprovada sem o comprimento disponível, e não como atendida.
        var hairpins = new List<Hairpin>();
        var anchorages = new List<EndAnchorage>();
        var atSupport = toSupports * bottom.Area / bottom.Count;
        var anchored = ends.Select((e, i) =>
        {
            var need = Math.Max(Anchorage.Necessary(bottom.Diameter, concrete, Tie(e), atSupport, AnchorageEnd.Hook, hookAlpha: Alpha(e.Support, toSupports)), Least(bottom.Diameter, concrete));
            if (e.Support.Width <= 0)
                return (Need: need, Room: double.NaN);
            if (Passes(e, toSupports))
                return (Need: Past(e, toSupports), Room: e.Support.Inner + e.Support.PastBottom);
            var room = Room(e.Support);
            var pin = Pins(e, toSupports, spared) ?? default;
            if (pin.Count == 0)
            {
                anchorages.Add(new(i == 0, need, room));
                return (Need: need, Room: room);
            }

            hairpins.Add(new Hairpin(i == 0, pin.Count, pin.Phi, Math.Min(e.Support.Inner + 2 * Anchorage.Basic(pin.Phi, concrete), length), pin.Climb));
            return (Need: room * Tie(e) / pin.Held, Room: room);
        }).ToList();
        var (anchorage, straight) = anchored.Where(a => !double.IsNaN(a.Room)).OrderByDescending(a => a.Need - a.Room).DefaultIfEmpty(anchored.MaxBy(a => a.Need)).First();
        if (!double.IsNaN(straight))
            checks.Add(new("ANCORAGEM_APOIO", $"Ancoragem das barras inferiores a partir da face do apoio extremo (com gancho{(hairpins.Count > 0 ? " e grampos" : "")})", "18.3.2.4.1",
                anchorage, straight, "m", straight >= anchorage - 1e-9));
        if (ends.Zip(anchored).Where(p => p.First.Support.Unknown).Select(p => p.Second.Need).DefaultIfEmpty(0).Max() is > 0 and var pending)
            checks.Add(new("ANCORAGEM_APOIO", "Ancoragem das barras inferiores no apoio em que elas não entram", "18.3.2.4.1", pending, double.NaN, "m", false));

        // Estribos: Asw/s, diâmetro de 5 mm a bw/10 e espaçamento máximo (18.3.3.2).
        // Com torção, o ramo externo leva a parte dele da cortante e o A90 inteiro (17.7.2.3): na soma dos ramos, um A90 por ramo.
        var hoops = transverse?.Invoke(shear, stirrups.Legs) ?? shear.Hoops(stirrups.Legs, torsion.A90PerS);
        checks.Add(new("ESTRIBOS", $"Estribos adotados cobrem Asw/s (modelo {(strutAngle is null ? "I" : "II")}, já com a mínima){(twisted ? " e a torção em cada ramo" : "")}{(transverse is null ? "" : deepTie > 0 ? ", pela malha da viga-parede" : ", com o que a viga pede a mais (suspensão da viga apoiada, contato com a capa)")}",
            twisted ? "17.4.2.2, 17.4.1.1.1 e 17.7.2.3" : "17.4.2.2 e 17.4.1.1.1",
            hoops * 1e4, stirrups.AreaPerLength * 1e4, "cm²/m", stirrups.AreaPerLength >= hoops - 1e-12));
        var sMax = MaxSpacing(d, vMax, shear.VRd2);
        checks.Add(new("ESPACAMENTO", "Espaçamento dos estribos ≤ smáx", "18.3.3.2", sMax, stirrups.Spacing, "m", stirrups.Spacing <= sMax + 1e-9));
        var across = LegSpacing(b, cover, stirrups);
        var acrossMax = MaxLegSpacing(d, vMax, shear.VRd2);
        checks.Add(new("RAMOS_ESTRIBO", "Distância entre os ramos do estribo na largura da viga ≤ st,máx", "18.3.3.2", acrossMax, across, "m", across <= acrossMax + 1e-9));
        checks.Add(new("DIAMETRO_ESTRIBO", "Diâmetro do estribo entre 5 mm e bw/10", "18.3.3.2", b / 10, stirrups.Diameter, "m",
            stirrups.Diameter >= 0.005 - 1e-9 && stirrups.Diameter <= b / 10 + 1e-9));
        var fit = Layers(bottom, b, cover, stirrups.Diameter, aggregate);
        checks.Add(new("CAMADAS", "Barras inferiores cabem na largura, nas camadas do critério", "18.3.2.2", maxLayers ?? 2, fit, "camadas", fit <= (maxLayers ?? 2)));
        var rise = Math.Max(FaceEdge(bottom, b, cover, stirrups.Diameter, aggregate), FaceEdge(upper, b, cover, stirrups.Diameter, aggregate, vibrator)) - cover - stirrups.Diameter;
        checks.Add(new("CENTRO_ARMADURA", "Centro das camadas a menos de 10 % de h da face de fora das barras", "17.2.4.1", 0.10 * h, rise, "m", rise < 0.10 * h));

        // Estribo fechado: perímetro pelo eixo e duas pontas de 135° com 5φt ≥ 5 cm (9.4.6.1).
        var (sb, sh) = (b - 2 * cover - stirrups.Diameter, h - 2 * cover - stirrups.Diameter);
        var stirrupLength = 2 * (sb + sh) + 2 * Math.Max(5 * stirrups.Diameter, 0.05);
        var count = (int)Math.Floor((length - 2 * cover) / stirrups.Spacing + 1e-9) + 1;

        var pairs = InnerLegs(b, cover, stirrups);
        return new BeamDetailingResult(shift, bars, count, stirrupLength, checks)
        {
            Hairpins = hairpins,
            Anchorages = anchorages,
            InnerStirrups = pairs.Count == 0 ? default : (pairs.Count, 2 * (pairs[0].To - pairs[0].From + sh) + 2 * Math.Max(5 * stirrups.Diameter, 0.05)),
        };

        // As barras da face que chegam ao apoio perdem o gancho e entram ℓb na viga alinhada, ou até onde ela deixa.
        void RunPast(bool isBottom, bool atStart, double past)
        {
            for (var i = 0; i < bars.Count; i++)
                if (bars[i] is var bar && bar.Bottom == isBottom && (atStart ? bar.HookStart : bar.HookEnd))
                {
                    var reach = Math.Min(Anchorage.Basic(bar.Diameter, concrete, goodBond: isBottom), past);
                    var more = reach + (atStart ? bar.Start : length - bar.End) - HookExtra(bar.Diameter);
                    bars[i] = atStart ? bar with { Start = -reach, HookStart = false, Length = bar.Length + more }
                        : bar with { End = length + reach, HookEnd = false, Length = bar.Length + more };
                }
        }

        // Momento que gasta a área do banzo da abertura, para a cobertura do diagrama contar com ela.
        double Chord(bool isBottom, double x) => (openings ?? []).Where(o => o.Bottom == isBottom && x >= o.From && x <= o.To).Select(o => o.Area * fyd * z).DefaultIfEmpty(0).Max();

        // Barras de comprimento parecido viram uma posição só, do começo da que começa antes ao fim da que acaba depois: nenhuma encurta.
        // As cortadas que sobram sozinhas saem de duas em duas, simétricas no estribo, enquanto a mais curta cresce até três vezes a tolerância.
        List<DetailedBar> Equal(IEnumerable<DetailedBar> face)
        {
            static double Grown(DetailedBar a, DetailedBar b, double shortest) => Math.Max(a.End, b.End) - Math.Min(a.Start, b.Start) - shortest;
            static DetailedBar Union(DetailedBar one, DetailedBar bar)
            {
                var (first, last) = (bar.Start < one.Start ? bar : one, bar.End > one.End ? bar : one);
                var hooks = (first.HookStart ? 1 : 0) + (last.HookEnd ? 1 : 0);
                return one with { Quantity = one.Quantity + bar.Quantity, Start = first.Start, End = last.End, HookStart = first.HookStart, HookEnd = last.HookEnd,
                    Length = last.End - first.Start + hooks * HookExtra(one.Diameter) };
            }

            var groups = new List<(DetailedBar Bar, double Shortest)>();
            foreach (var bar in face)
            {
                var own = bar.End - bar.Start;
                var i = groups.FindIndex(g => Grown(g.Bar, bar, Math.Min(g.Shortest, own)) <= equalWithin + 1e-9);
                if (i < 0)
                    groups.Add((bar, own));
                else
                    groups[i] = (Union(groups[i].Bar, bar), Math.Min(groups[i].Shortest, own));
            }

            // Da mais longa à mais curta, cada uma sozinha ou com a seguinte: o arranjo com menos sozinhas e, entre esses, com menos aço a mais.
            var alone = groups.Select(g => g.Bar).Where(x => x.Quantity == 1).OrderByDescending(x => x.End - x.Start).ToList();
            var best = new (int Alone, double Grown, List<DetailedBar> Bars)[alone.Count + 1];
            best[^1] = (0, 0, []);
            for (var k = alone.Count - 1; k >= 0; k--)
            {
                best[k] = (best[k + 1].Alone + 1, best[k + 1].Grown, [alone[k], .. best[k + 1].Bars]);
                if (k + 1 < alone.Count && alone[k] is var a && alone[k + 1] is var b && Math.Min(a.End, b.End) > Math.Max(a.Start, b.Start)
                    && Grown(a, b, b.End - b.Start) is var grown && grown <= 3 * equalWithin + 1e-9
                    && (best[k + 2].Alone, best[k + 2].Grown + grown).CompareTo((best[k].Alone, best[k].Grown)) < 0)
                    best[k] = (best[k + 2].Alone, best[k + 2].Grown + grown, [Union(a, b), .. best[k + 2].Bars]);
            }

            return [.. groups.Select(g => g.Bar).Where(x => x.Quantity > 1), .. best[0].Bars];
        }

        // Barras de uma face: as "full" primeiras vão de ponta a ponta; cada uma das outras cobre o trecho em que o
        // diagrama decalado passa da capacidade das que ficam, com ℓb e 10φ (Figura 18.3).
        IEnumerable<DetailedBar> Face(bool isBottom, AdoptedBars set, int full, Func<double, double> moment)
        {
            // As pontas têm gancho: a perna fica com a face de fora no cobrimento, e o eixo dela meio φ para dentro.
            var tip = cover + set.Diameter / 2;
            var ends = (Start: tip - startSupport.Outer, End: length - tip + endSupport.Outer);
            var hook = HookExtra(set.Diameter);
            var straight = ends.End - ends.Start;
            var bar = set.Area / set.Count;
            var lb = Anchorage.Basic(set.Diameter, concrete, goodBond: isBottom);
            const int n = 400;
            // Tração normal pequena sem momento em cima: o porta-estribo leva o que o traspasse dele com os negativos ancora (15φ e 20 cm, 9.5.2.2.1).
            var lapped = hanger is { } thin ? 2 * Math.PI * thin * thin / 4 * fyd * z * Math.Min(1, Math.Max(0.20, 15 * thin) / (2 * Anchorage.Basic(thin, concrete, goodBond: false))) : 0;
            // Em cima as duas dos cantos só correm o vão se ele pede aço ali: torção, tração, compressão da armadura dupla ou viga-parede.
            if (!isBottom && hanger < set.Diameter - 1e-9 && torsion.Face <= 0 && deepTie <= 0 && full == 2 && points.All(p => p.VPulled <= 0)
                && RectangularBeamFlexure.Design(b, h, d, cover + stirrups.Diameter + set.Diameter / 2, mPosMax, concrete).AsCompression <= 0
                && Apart(Enumerable.Range(0, n + 1).Select(i => length * i / n).Where(x => moment(x) > 1e-9 + Math.Min(lapped, Shifted(points, x, shift, p => p.TopPull))).ToList(), full * bar * fyd * z, 1.5) is { } pair)
            {
                yield return Cut(pair.Left.Start, pair.Left.End) with { Quantity = full, Role = "do apoio" };
                yield return Cut(pair.Right.Start, pair.Right.End) with { Quantity = full, Role = "do apoio" };
            }
            else
                yield return new DetailedBar("", isBottom, Math.Min(full, set.Count), set.Diameter, ends.Start, ends.End, true, true, straight + 2 * hook,
                    isBottom ? "corrida até os apoios" : "corrida (porta-estribos)");
            for (var k = full + 1; k <= set.Count; k++)
            {
                // A torção gasta a parte dela em todo o comprimento: só o resto da face cobre o diagrama.
                var below = ((k - 1) * bar - torsion.Face) * fyd * z;
                var at = (k * bar - torsion.Face) * fyd * z;
                var need = Enumerable.Range(0, n + 1).Select(i => length * i / n).Where(x => moment(x) > below + 1e-9).ToList();
                if (need.Count == 0)
                {
                    yield return new DetailedBar("", isBottom, 1, set.Diameter, ends.Start, ends.End, true, true, straight + 2 * hook, "corrida (sobra)");
                    continue;
                }

                if (!isBottom && Apart(need, at) is { } split)
                {
                    yield return Cut(split.Left.Start, split.Left.End);
                    yield return Cut(split.Right.Start, split.Right.End);
                }
                else
                {
                    var (start, end) = Reach(need, at);
                    yield return Cut(start, end);
                }
            }

            // Pontas das duas barras, uma por apoio, quando o trecho sem pedido entre elas deixa a folga do critério.
            ((double Start, double End) Left, (double Start, double End) Right)? Apart(List<double> need, double at, double least = 0)
            {
                var gap = splitNegatives is null ? 0 : Enumerable.Range(1, Math.Max(need.Count - 1, 0)).FirstOrDefault(i => need[i] - need[i - 1] > 1.5 * length / n);
                return gap > 0 && Reach(need[..gap], at) is var left && Reach(need[gap..], at) is var right && right.Start - left.End >= Math.Max(splitNegatives!.Value, least) - 1e-9
                    ? (left, right) : null;
            }

            // Pontas da barra que cobre um trecho do diagrama: ℓb do ponto em que ela é toda necessária, 10φ do ponto em que deixa de ser.
            (double Start, double End) Reach(List<double> need, double at)
            {
                var full2 = need.Where(x => moment(x) >= at).ToList();
                // Nenhum ponto pede a barra inteira: ela ancora a partir dos picos do trecho, que no negativo são os apoios.
                if (full2.Count == 0)
                {
                    var peak = need.Max(moment);
                    full2 = need.Where(x => moment(x) >= peak - 1e-9).ToList();
                }

                var (a1, a2) = (full2[0], full2[^1]);
                return (Math.Min(need[0] - 10 * set.Diameter, a1 - lb), Math.Max(need[^1] + 10 * set.Diameter, a2 + lb));
            }

            DetailedBar Cut(double start, double end)
            {
                var (hookStart, hookEnd) = (start <= ends.Start, end >= ends.End);
                (start, end) = (Math.Max(start, ends.Start), Math.Min(end, ends.End));
                return new DetailedBar("", isBottom, 1, set.Diameter, start, end, hookStart, hookEnd,
                    end - start + (hookStart ? hook : 0) + (hookEnd ? hook : 0), "cortada");
            }
        }
    }

    // As de tração da flexão retangular, já com a mínima.
    private static double Required(double b, double h, double d, double dCompression, double moment, ConcreteDesignParameters concrete) =>
        RectangularBeamFlexure.Design(b, h, d, dCompression, moment, concrete).As;

    /// <summary>Envoltória da viga a partir das estações de cada combinação última (My e Vz da convenção do núcleo).</summary>
    /// <param name="arm">h/2 − 0,1·d, o braço com que a tração normal entra no momento de cada face, m.</param>
    public static IReadOnlyList<BeamEnvelopePoint> Envelope(IEnumerable<IReadOnlyList<Design.SectionForces>> combinations,
        Func<Design.SectionForces, bool>? pulled = null, double arm = 0)
    {
        return combinations.SelectMany(c => c).GroupBy(f => Math.Round(f.X, 6))
            .Select(g => new BeamEnvelopePoint(g.Key, Math.Max(0, g.Max(f => f.My)), Math.Min(0, g.Min(f => f.My)), g.Max(f => Math.Abs(f.Vz)),
                g.Where(f => pulled?.Invoke(f) == true).Select(f => Math.Abs(f.Vz)).DefaultIfEmpty(0).Max(),
                Math.Max(0, g.Max(f => f.N)), Extra(g, 1), Extra(g, -1)) { Bearing = (Math.Max(0, g.Max(f => f.Vz)), Math.Max(0, -g.Min(f => f.Vz))) })
            .OrderBy(p => p.X).ToList();

        double Extra(IEnumerable<Design.SectionForces> at, int face) =>
            Math.Max(0, at.Max(f => face * f.My + Math.Max(f.N, 0) * arm)) - Math.Max(0, at.Max(f => face * f.My));
    }

    /// <summary>
    /// Da face da viga ao centro das barras dela, m, com as camadas cheias a partir da face e o passo que o desenho usa entre
    /// elas (φ mais o vão livre horizontal de 18.3.2.2, que passa do vertical).
    /// </summary>
    public static double FaceEdge(AdoptedBars bars, double b, double cover, double stirrup, double aggregate = 0.019, double vibrator = 0)
    {
        ArgumentNullException.ThrowIfNull(bars);
        var pitch = LayerPitch(bars.Diameter, aggregate);
        var perLayer = PerLayer(bars.Diameter, b, cover, stirrup, aggregate, vibrator);
        return cover + stirrup + bars.Diameter / 2 + pitch * Enumerable.Range(0, bars.Count).Sum(i => i / perLayer) / bars.Count;
    }

    // Passo entre camadas, igual ao horizontal, e barras que cabem em cada uma.
    internal static double LayerPitch(double diameter, double aggregate) => diameter + Math.Max(Math.Max(0.020, diameter), 1.2 * aggregate);

    internal static int PerLayer(double diameter, double b, double cover, double stirrup, double aggregate, double vibrator = 0) =>
        Math.Max(2, BarChoice.PerLayer(b - 2 * (cover + stirrup), diameter, aggregate, vibrator));

    /// <summary>Maior espaçamento dos estribos ao longo da viga (NBR 6118:2023, 18.3.3.2), m.</summary>
    public static double MaxSpacing(double d, double vMax, double vRd2) => vMax <= 0.67 * vRd2 ? Math.Min(0.6 * d, 0.300) : Math.Min(0.3 * d, 0.200);

    /// <summary>Maior distância entre ramos vizinhos do estribo na largura da viga (NBR 6118:2023, 18.3.3.2), m.</summary>
    public static double MaxLegSpacing(double d, double vMax, double vRd2) => vMax <= 0.20 * vRd2 ? Math.Min(d, 0.800) : Math.Min(0.6 * d, 0.350);

    /// <summary>Distância entre eixos de ramos vizinhos, divididos por igual na largura, m.</summary>
    public static double LegSpacing(double b, double cover, AdoptedStirrups stirrups) => (b - 2 * cover - stirrups.Diameter) / (stirrups.Legs - 1);

    /// <summary>
    /// Eixos dos dois ramos verticais de cada estribo de dentro (4 ramos ou mais), da face lateral, m: os ramos ficam divididos por
    /// igual na largura e fecham de dois em dois, porque o estribo da cortante precisa do ramo horizontal (18.3.3.2). Número
    /// ímpar de ramos leva um a mais.
    /// shortcut: não procura o canto junto de uma barra longitudinal; o ramo anda até a barra mais próxima na montagem.
    /// </summary>
    public static IReadOnlyList<(double From, double To)> InnerLegs(double b, double cover, AdoptedStirrups stirrups)
    {
        var legs = stirrups.Legs + stirrups.Legs % 2;
        var (first, step) = (cover + stirrups.Diameter / 2, LegSpacing(b, cover, stirrups with { Legs = legs }));
        return [.. Enumerable.Range(0, legs / 2 - 1).Select(i => (first + (2 * i + 1) * step, first + (2 * i + 2) * step))];
    }

    /// <summary>Diâmetro do pino de dobramento dos ganchos (Tabela 9.1): 6φ no fio de 5 mm, que é CA-60 (<see cref="RebarPlacement.Steel"/>);
    /// no CA-50, 5φ abaixo de 20 mm e 8φ a partir dele.</summary>
    public static double MandrelDiameter(double diameter) => (diameter <= 0.005 + 1e-9 ? 6 : diameter < 0.020 - 1e-9 ? 5 : 8) * diameter;

    /// <summary>Diâmetro do pino dos estribos (Tabela 9.2): 3φt até 10 mm, 5φt abaixo de 20 mm e 8φt a partir dele (CA-50; o fio de 5 mm é CA-60, com o mesmo 3φt).</summary>
    public static double StirrupMandrel(double diameter) => (diameter <= 0.010 + 1e-9 ? 3 : diameter < 0.020 - 1e-9 ? 5 : 8) * diameter;

    /// <summary>
    /// Pino da barra longitudinal dobrada no nó de pórtico (18.2.2): 15φ no CA-50 (18φ no fio de 5 mm, CA-60) na proporção de σs/fyd
    /// (<paramref name="stress"/>), e nunca menos que o do gancho. Vezes o número de <paramref name="layers"/> que dobram juntas: ficam no
    /// mesmo plano, à distância mínima uma da outra.
    /// </summary>
    public static double FrameBend(double diameter, double stress, int layers = 1) =>
        layers * Math.Max(MandrelDiameter(diameter), (diameter <= 0.005 + 1e-9 ? 18 : 15) * diameter * Math.Clamp(stress, 0, 1));

    /// <summary>Acréscimo de um gancho em ângulo reto ao comprimento reto: arco de 90° pelo eixo da barra e ponta de 8φ (9.4.2.3-c).</summary>
    public static double HookExtra(double diameter) => Math.PI / 4 * (MandrelDiameter(diameter) + diameter) + 8 * diameter;

    // Camadas pela BarChoice com a quantidade e o diâmetro adotados.
    private static int Layers(AdoptedBars bars, double width, double cover, double stirrup, double aggregate)
    {
        try
        {
            return BarChoice.ForArea(bars.Area * (1 - 1e-9), width, cover, stirrup, aggregate, [bars.Diameter]).Layers;
        }
        catch (ArgumentException)
        {
            return int.MaxValue;
        }
    }

    // Diagrama decalado de a_ℓ: o maior momento num raio de a_ℓ, com a envoltória interpolada linearmente.
    internal static double Shifted(IReadOnlyList<BeamEnvelopePoint> points, double x, double shift, Func<BeamEnvelopePoint, double> value)
    {
        double At(double t)
        {
            if (t <= points[0].X) return value(points[0]);
            if (t >= points[^1].X) return value(points[^1]);
            var i = 1;
            while (points[i].X < t) i++;
            var (p, q) = (points[i - 1], points[i]);
            return q.X - p.X < 1e-12 ? value(q) : value(p) + (value(q) - value(p)) * (t - p.X) / (q.X - p.X);
        }

        var best = At(x);
        foreach (var p in points.Where(p => Math.Abs(p.X - x) <= shift))
            best = Math.Max(best, value(p));
        return Math.Max(Math.Max(best, At(x - shift)), At(x + shift));
    }
}
