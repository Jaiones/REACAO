using System.Reflection;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Editor.Session;

/// <summary>
/// Correções contra a segurança (CHANGELOG, "Não publicado") e o que refazer num projeto gravado antes delas. O arquivo não
/// guarda resultados: abrir e calcular já usa a conta nova; o que fica velho é o que o arquivo guarda (galpão ou vento
/// gerados, ponte rolante) e o memorial ou verificação já entregues.
/// </summary>
/// <remarks>Cada correção leva o formato do arquivo no dia em que entrou no main. Arquivo de formato menor foi gravado antes
/// dela com certeza. No mesmo formato não dá para saber (o formato só muda com o arquivo): vai num aviso mais brando
/// ("pode ter sido gravado antes"). Desde o formato 50 o arquivo grava o nível (Core.Model.SafetyFixLevel; abrir e
/// salvar não o sobe): o nível N quer dizer "tem as N primeiras correções desta lista".
/// A lista numerada está fechada: correção nova é um arquivo em Session/Correcoes, com o nome Correcao + PR (e uma letra se o
/// PR tem mais de uma), como o LEIAME de lá mostra. Assim dois PRs não disputam o mesmo número (ADR 0291).</remarks>
public static partial class SafetyFixes
{
    /// <summary>Uma correção: PR, formato do arquivo quando entrou, os elementos do modelo que ela toca e o que refazer.</summary>
    public sealed record Fix(int Pr, int Format, Func<StructuralModel, IEnumerable<EntityRef>> Targets, string Redo)
    {
        /// <summary>Posição na lista numerada; 0 nas que têm arquivo próprio.</summary>
        public int Level { get; init; }

        /// <summary>Nome: o número na lista numerada ou o do arquivo próprio, sem "Correcao".</summary>
        public string Name { get; init; } = "";

        /// <summary>O projeto já foi conferido com esta correção.</summary>
        public bool In(SafetyFixLevel saved) => Level > 0 ? Level <= saved.Level : saved.LaterNames.Contains(Name);

        /// <summary>O modelo tem algo que a correção toca.</summary>
        public bool Applies(StructuralModel model) => Targets(model).Any();
    }

    private static bool Is(Material m, MaterialKind kind) => m.Kind == kind;
    private static bool IsConcrete(Material m) => m.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;
    private static IEnumerable<EntityRef> Members(StructuralModel m, Func<Material, bool> material) =>
        m.Members.Where(x => material(x.Material)).Select(x => new EntityRef(EntityKind.Member, x.Id));
    private static IEnumerable<EntityRef> Plates(StructuralModel m, Func<Material, bool>? material = null) =>
        m.Plates.Where(p => material?.Invoke(p.Material) ?? true).Select(p => new EntityRef(EntityKind.Plate, p.Id));
    private static IEnumerable<EntityRef> Steel(StructuralModel m) => Members(m, x => Is(x, MaterialKind.Steel));
    private static IEnumerable<EntityRef> Concrete(StructuralModel m) => Members(m, IsConcrete).Concat(Plates(m, IsConcrete));
    // Vento gerado: os panos que recebem a pressão (sem panos, as barras).
    private static IEnumerable<EntityRef> Wind(StructuralModel m) => m.Wind is null ? []
        : m.LoadPanels.Count > 0 ? m.LoadPanels.Select(p => new EntityRef(EntityKind.Panel, p.Id)) : m.Members.Select(x => new EntityRef(EntityKind.Member, x.Id));
    private static IEnumerable<EntityRef> Footings(StructuralModel m) => m.Foundations.SelectMany(f => f.Columns).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct();
    // Sapata de um pilar retangular com os lados trocados em relação à orientação dele (a geração antiga punha o maior em a).
    private static IEnumerable<EntityRef> SwappedFootings(StructuralModel m) => m.Foundations.Where(f => f.Columns is [var c]
        && Math.Abs(c.Ap - c.Bp) > 1e-6 && m.Members.FirstOrDefault(x => (x.Start.Id == c.Node || x.End.Id == c.Node) && m.EffectiveDesign(x).Role == MemberRole.Column) is { } col
        && Editing.PropertyEdits.ColumnSides(col, f.Rotation) is { } sides && Math.Abs(sides.Ap - c.Bp) < 1e-6 && Math.Abs(sides.Bp - c.Ap) < 1e-6)
        .Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node));
    private static IEnumerable<EntityRef> Tubes(StructuralModel m) =>
        m.Members.Where(x => x.Section.Name.StartsWith("Tubo", StringComparison.Ordinal)).Select(x => new EntityRef(EntityKind.Member, x.Id));
    private static IEnumerable<EntityRef> Connections(StructuralModel m) => m.Connections.Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct();

    // Formato que passou a gravar o nível: arquivo desse formato em diante sem nível veio de um antigo aberto e salvo.
    private const int LevelFormat = 50;

    // A malha segue o primeiro lado do contorno; as barras, o eixo x da placa.
    private static bool SlabAxesDiffer(Plate p) => p.Kind == PlateKind.Slab && (p.Tendons is { Count: > 0 } || p.DesignAxes().X is var x
        && p.Outline.Select((a, i) => (Side: p.Outline[(i + 1) % p.Outline.Count] - a, First: i == 0)).Any(e => Math.Abs(Vector3.Dot(e.Side, x)) / Math.Max(e.Side.Length, 1e-9)
            is var c && (e.First ? c < 0.999 : c is > 0.001 and < 0.999)));

    /// <summary>Em ordem de entrada na lista: nunca inserir no meio, só no fim (o nível N quer dizer "as N primeiras").</summary>
    public static IReadOnlyList<Fix> All { get; } = new Fix[]
    {
        new(1029, 43, Connections, "emendas parafusadas: verifique de novo (mesa na seção dos furos)"),
        new(1034, 43, Steel, "galpões gerados: gere de novo (terças e longarinas com carga a menos)"),
        new(1055, 43, Connections, "bases de pilar tubular engastadas: verifique de novo (momento ignorado)"),
        new(1059, 43, Footings, "sapatas de galpão leve: verifique de novo (tombamento com pilar tracionado)"),
        new(1119, 46, Wind, "vento em planta L, T ou U: gere de novo (cobertura)"),
        new(1139, 46, Concrete, "vigas de concreto com torção, flexo-tração ou armadura editada: verifique de novo"),
        new(1140, 46, Steel, "galpões gerados: gere de novo (mesa interna travada onde não devia)"),
        new(1105, 47, Steel, "tubos retangulares e oblongos à flexão: verifique de novo (até 17 % e 31 % contra a segurança)"),
        new(1169, 47, Wind, "vento em planta L, T ou U: gere de novo (paredes do pátio e canto reentrante)"),
        new(1178, 48, m => Members(m, x => Is(x, MaterialKind.Timber)), "madeira colada: verifique de novo (k_mod3 das emendas dentadas)"),
        new(1191, 49, Steel, "galpões gerados: gere de novo (terça sem girar com o telhado)"),
        new(1197, 49, m => m.LoadPanels.Select(p => new EntityRef(EntityKind.Panel, p.Id)).Concat(Plates(m)), "cargas de pano, punção de borda e de canto e lajes desenhadas no sentido horário: verifique de novo"),
        new(1206, 49, m => Plates(m), "lajes contínuas: verifique de novo (armadura negativa até 47 % menor)"),
        new(1220, 49, Steel, "cantoneiras simples: verifique de novo (cortante não verificada)"),
        new(1228, 49, m => m.Plates.Count > 0 ? Members(m, IsConcrete) : [], "vigas que recebem laje: verifique de novo (cortante junto ao pilar)"),
        new(1245, 49, Concrete, "lajes finas, muros, escadas, reservatórios e vigas de alavanca: verifique de novo (armadura de compressão)"),
        new(1258, 49, Footings, "blocos sobre estacas e sapatas de divisa ou associadas: verifique de novo"),
        new(1261, 49, Wind, "vento em prédio de vários pavimentos: gere de novo (torção da excentricidade)"),
        new(1263, 49, Concrete, "pilares com excentricidade diferente no pé e no topo: verifique de novo"),
        new(1275, 49, m => m.Levels.Count > 1 ? m.Members.Select(x => new EntityRef(EntityKind.Member, x.Id)) : [], "pavimentos copiados para outro pé-direito com carga nos pilares: confira a altura das cargas"),
        new(1278, 49, Concrete, "vigas-parede, balanços curtos, escadas, consolos, muros e reservatórios: verifique de novo"),
        new(1282, 49, Connections, "torres de cantoneira com pé engastado: verifique de novo as bases"),
        new(1288, 49, Steel, "galpões com ponte rolante: gere a ponte de novo (cortante até 31 % menor)"),
        new(1294, 49, Footings, "sapatas: verifique de novo (área comprimida mínima da base)"),
        new(1301, 49, Concrete, "muros de arrimo: verifique de novo (peso como ação favorável)"),
        new(1322, 49, m => m.Members.Select(x => new EntityRef(EntityKind.Member, x.Id)), "cargas em posição relativa lançadas depois de mover um nó: confira a posição"),
        // Daqui em diante, na ordem em que entram na lista (o nível gravado conta por ela, não pela data do merge).
        new(1319, 49, Connections, "bases engastadas de pilar de perfil I: verifique de novo (solda do pilar na placa)"),
        new(1348, 50, m => m.Wind is null ? [] : Plates(m), "lajes por faixas em plano inclinado com pressão normal (vento no telhado): calcule de novo"),
        new(1348, 50, m => Plates(m), "laje nervurada em grelha com fator de rigidez abaixo de 1: refaça a estabilidade global"),
        new(1387, 50, m => m.Plates.Where(p => IsConcrete(p.Material) && SlabAxesDiffer(p)).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes com o contorno começando por um lado em Y, com lado inclinado ou com cabos: verifique de novo (armaduras de x e y trocadas)"),
        new(1356, 50, Connections, "emendas com talas: verifique de novo (rasgamento da tala e da mesa)"),
        new(1356, 50, Connections, "pés de escada: verifique de novo (tração com corte no chumbador)"),
        new(1356, 50, Connections, "chapa de extremidade estendida, joelho e cumeeira: verifique de novo (pressão de contato na cortante)"),
        new(1365, 51, m => m.SeismicCases.Count > 0 ? m.Members.Select(x => new EntityRef(EntityKind.Member, x.Id)) : [], "sismo por espectro com modos abaixo de 90 % da massa: aumente os modos e calcule de novo"),
        new(1313, 49, Steel, "vigas I com carga concentrada no meio do vão: verifique de novo (alma sob a carga, NBR 8800 5.7)"),
        new(1405, 50, m => m.Members.Where(x => m.EffectiveDesignOptions(x).ContainsKey(Reacao.Codes.Design.CompositeBeamKeys.SlabThickness)).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas mistas: verifique a flecha de novo (saía de 2 a 3 vezes menor)"),
        new(1419, 50, m => m.TimberBuiltUps.Select(b => new EntityRef(EntityKind.Member, b.Member)), "peças compostas de madeira: verifique de novo (flecha da viga com pinos até 4 vezes menor, torção sem conta)"),
        new(1420, 50, Stretched, "vão ou pé-direito mudado depois de lançado: confira K·L, Lb e travamentos digitados em metros e o contorno dos panos de fechamento (ficavam nas medidas antigas)"),
        new(1331, 50, Tubes, "treliças de tubo com barras soldadas no banzo em mais de um plano: verifique de novo os nós (fator μ e tipos misturados)"),
        new(1416, 52, Tubes, "nós soldados de tubo com o banzo fletido no nó: verifique de novo (momento do banzo em n_p, EN 1993-1-8)"),
        new(1372, 51, Connections, "ligações de vigas que apoiam laje: verifique de novo e refaça o memorial (saíam não verificadas e escondiam reprovações)"),
        new(1379, 51, Steel, "pilares mistos com sucção do vento e barras de aço com carga localizada, torção ou formado a frio: verifique de novo (flexão do misto sem verificação; o resto passa a pendência)"),
        new(1423, 52, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed, TwoWay: true }).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes nervuradas em duas direções: calcule e verifique de novo (a casca torcia como laje maciça; momento positivo da nervura até uns 35 % menor)"),
        new(1443, 52, m => m.Analysis.PDelta.Enabled ? m.Members.Select(x => new EntityRef(EntityKind.Member, x.Id)) : [], "projetos com P-Delta ligado (galpões e prédios gerados saem assim): memoriais, verificações e trocas de perfil pedidos ao assistente saíam em 1ª ordem; refaça-os (o botão Calcular já fazia a 2ª ordem)"),
        new(1447, 53, m => m.Connections.Where(c => c.Generated is null).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "ligações gravadas antes de o arquivo guardar a geometria da geração: se algum nó foi movido ou alguma barra girada depois de gerar as ligações, gere-as de novo (as peças seguiam a geometria antiga, sem aviso)"),
        new(1448, 53, BasesAtDifferentLevels, "fundações em cotas diferentes: refaça a estabilidade global (γz, B2 e α viam só os pilares da base mais funda e saíam errados, para mais ou para menos)"),
        new(1446, 54, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares de concreto sem viga ou laje travando uma direção num nível: verifique de novo (o comprimento de flambagem era o do lance, não o até o travamento)"),
        new(1446, 54, Concrete, "vigas e lajes de concreto com mais de uma combinação frequente ou quase permanente (vento): verifique de novo fissuras e flechas (só a primeira da lista entrava)"),
        new(1446, 54, Footings, "sapatas: verifique de novo (o tirante não tinha armadura mínima)"),
        new(1446, 54, m => m.Plates.Where(p => p.System is { Type: SlabType.Lattice or SlabType.PrecastJoist, PinnedRibs: false }).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes treliçadas e de vigota: a armadura positiva saía da vigota engastada, menor que a da biapoiada; confira a vigota"),
        new(1455, 54, OffsetBeamsUnderSlabs, "lajes sobre viga com trecho rígido para o lado (pilar fora do eixo da viga): calcule e verifique de novo (a borda da laje ficava solta da viga, sem aviso)"),
        new(1457, 54, Footings, "sapatas com momento: verifique de novo (quando a base descola no ELU, a face de cima da aba fica tracionada pelo peso da sapata e do aterro, e isso não era verificado)"),
        new(1459, 54, UpsideDownSteel, "barras de aço giradas de 180° com travamento de mesa, correntes ou telha: verifique de novo (a mesa de cima era tomada como a de baixo, e a gravidade como sucção)"),
        new(1460, 54, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null && m.Plates.Count(o => o.Kind == PlateKind.Slab) > 1).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes maciças vizinhas: refaça as barras e as folhas de laje (o negativo da borda comum saía com a armadura da laje de menor número, menor que a da sacada ao lado)"),
        new(1466, 54, LibraryConnections, "ligações de topo de pilar (tê, assento, console, chapas ou tês de momento, dupla cantoneira), joelho e cumeeira com mísula, console enrijecido e cartela: verifique de novo (parafusos acima do pilar, solda da ponta da mísula e da cartela contada onde não encostava)"),
        new(1468, 54, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template is "Gusset" or "Brace" or "Crossing").Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "cartelas de contraventamento e de mão-francesa: gere-as de novo (no banzo U a chapa podia encostar só na ponta da aba, com o filete fora de 60° a 120°; com cantoneira ou U, em parte dos planos, a chapa ficava do lado da outra aba, longe dos parafusos; na barra girada, a borda ficava afastada da mesa)"),
        new(1473, 54, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role is MemberRole.Column or MemberRole.Beam).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas e pilares de concreto: refaça as barras e as folhas de armação (na troca de passo dos estribos da viga e entre lances do pilar sobrava um vão maior que o passo, e a espera do pilar podia ficar para fora do estribo do lance de cima)"),
        new(1474, 54, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template == "ChannelJoint").Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "nós soldados de treliça de U: verifique de novo (a barra de alma que chegava ao banzo pelo lado da alma, sem aba onde soldar, era verificada como encaixada; gire esse banzo 180° e gere as ligações de novo)"),
        new(1471, 54, m => Templated(m, "TubeCap", "IStub", "FlyBrace"), "chapa de topo de montante sobre pilar, toco de diagonal I e mão-francesa: gere de novo (a solda de fora da chapa de topo e, no topo do pilar, metade da do toco ficavam sem onde apoiar; o parafuso da mão-francesa ficava na ponta da cantoneira, sem a distância à borda que a conta usa)"),
        new(1479, 54, Footings, "sapatas com força horizontal, momento ou pilar tracionado: verifique de novo (o deslizamento usava fator 1,5 em serviço e o arrancamento e o tombamento contavam 0,9 do peso; a NBR 6122:2019, 6.2.1.1.2, pede o ELU com o peso dividido por 1,2 e o atrito por 1,4; use o ajuste automático se reprovar)"),
        new(1477, 54, SwappedFootings, "sapatas com pilar retangular: confira a posição do pilar (a geração de sapatas punha o lado maior do pilar sempre na direção a, girando a sapata em 90° quando o lado maior estava em Y)"),
        new(1478, 54, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && (p.Regions ?? []).Any(r => r.Kind == SlabRegionKind.Solid) || p is { Kind: PlateKind.Slab, System: null } && m.Plates.Count(o => o.Kind == PlateKind.Slab) > 1).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "nervuradas com região maciça e sacadas: verifique de novo e refaça as barras e as folhas de laje (as barras de cima da região maciça não tinham gancho nem ancoravam até a face do pilar de borda, o positivo dentro dela não tinha barra embaixo, e a sacada sem viga dos lados saía sem barra de cima na outra direção)"),
        new(1483, 54, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material)).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "flecha das lajes de concreto (maciças, nervuradas e de vigota): verifique de novo (a descida das vigas de apoio levava a fissuração e a fluência da laje, e não as da própria viga, e com a não linearidade de 15.7.3 a flecha elástica voltava à rigidez integral pelo 0,4 das vigas em vez do 0,3 da laje; viga mais fissurada que a laje dava flecha menor)"),
        new(1481, 54, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template == "ChannelJoint").Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "nós soldados de treliça de U: gere-os de novo (o cordão contava a borda da aba onde fica a barra vizinha e o lado errado das abas da barra de alma; as pontas não eram recortadas)"),
        new(1482, 54, BeamsEndingAtColumns, "vigas de concreto com pilar na ponta da corrida e pilares do último lance: refaça as barras e as folhas (a barra de cima da viga parava no pilar com gancho de 8φ, e a do pilar no nó, no meio da altura da viga, sem completar a ancoragem; agora a da viga desce pelo nó, a do pilar sobe até o topo da viga e dobra, e a verificação aponta quando não cabe)"),
        new(1485, 54, m => m.Members.Where(x => (m.EffectiveDesign(x).Deflection?.Active ?? m.DeflectionGroupOf(x.Id)?.Limits.Active) is not null).Select(x => new EntityRef(EntityKind.Member, x.Id)), "barras com limite de flecha ativa (depois da parede) no critério: verifique de novo (o cálculo não lia esse limite; nas vigas de concreto ele passa a ser verificado pela Tabela 13.3 da NBR 6118, e nas de aço e de madeira vira pendência)"),
        new(1486, 54, m => m.Foundations.Where(f => f.Pedestal(m) is { Height: > 0 } or { PlateBuried: true }).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "fundações de pilar de aço com aterro: verifique de novo e refaça as barras (a fundação ficava logo abaixo da placa, sem o pilarete até ela: o momento da força horizontal no aterro e o peso do pilarete ficavam de fora, e o pilarete não tinha armadura)"),
        new(1489, 54, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null && IsConcrete(p.Material)).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes maciças de concreto: verifique a flecha e as fissuras de novo (só o momento positivo contava: a laje em balanço saía com a flecha da seção sem fissura, e a abertura de fissuras em cima dos apoios não era verificada)"),
        new(1490, 54, m => m.Connections.Where(c => c is ColumnBaseConnection && m.Foundations.Any(f => f.Pedestal(m).Height > 0 && f.Columns.Any(x => x.Node == c.Node)) || c is GenericConnection { Template: "ChannelJoint" }).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "bases sobre pilarete (sapata com aterro) e nós soldados de treliça de U: verifique de novo (o cone dos chumbadores usava as bordas da sapata em vez das faces do pilarete e não pedia a armadura de suspensão; a ponta da barra de alma não levava o momento do cordão fora do eixo)"),
        new(1492, 54, m => m.Members.Where(x => x.Section.Profile is { Arrangement: null } && x.Section is { ShearAreaY: 0, ShearAreaZ: 0 }).Select(x => new EntityRef(EntityKind.Member, x.Id)), "barras de perfil de catálogo: calcule e verifique de novo (a flecha e os deslocamentos não somavam a deformação por cortante da alma: uns 3% com L/h 20 e 10% a 15% com L/h 8 a 10 numa viga I; os esforços de estruturas hiperestáticas também mudam um pouco)"),
        new(1499, 54, m => m.Members.Where(x => x.Section.Profile is { Arrangement: "DoubleStar" or "DoubleVertex" }).Select(x => new EntityRef(EntityKind.Member, x.Id)), "duplas cantoneiras em Z ou opostas pelos vértices: verifique a esbeltez de novo (o limite de 200 ou 300 era conferido nos eixos horizontal e vertical da dupla, e não no eixo inclinado de menor inércia; a esbeltez saía até um terço menor)"),
        new(1496, 54, m => BeamsEndingAtColumns(m).Where(r => m.FindMember(r.Number) is { } x && Math.Abs(x.Start.X - x.End.X) < 1e-6 && Math.Abs(x.Start.Y - x.End.Y) < 1e-6), "pilares de concreto do último lance: refaça as barras e as folhas (no pilar mais largo que a viga do topo, as barras subiam fora da largura da viga, fora do concreto, e a ancoragem passava; agora desviam a 1:6 para dentro dela ou param no topo do pilar, e a verificação aponta quando a perna não basta)"),
        new(1496, 54, m => m.Foundations.Where(f => f.Kind == FoundationKind.PileCap && f.Piles is { Count: >= 3 } p && p.Select(x => Math.Round(Math.Sqrt(x.X * x.X + x.Y * x.Y), 3)).Distinct().Count() > 1).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "blocos com estacas fora de polígono regular: verifique de novo e refaça as barras (com momento no pilar, o tirante de cada direção somava as estacas de um lado, mas as barras saem divididas por igual entre as filas de estacas, e a fila mais carregada ficava com menos aço do que pede; agora cada fila leva o tirante da pior)"),
        new(1503, 54, m => m.Foundations.Where(FoundationDesigner.FlexibleAcross).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas de divisa e associadas: verifique de novo (sapata flexível na largura, com h menor que um terço de b menos o lado do pilar, passava pelo modelo de bielas da rígida, sem aviso; agora sai como não verificada até a altura subir)"),
        new(1518, 54, m => BeamsEndingAtColumns(m).Where(r => m.FindMember(r.Number) is { } x && (Math.Abs(x.Start.X - x.End.X) > 1e-6 || Math.Abs(x.Start.Y - x.End.Y) > 1e-6)), "vigas de concreto que terminam em pilar com mais de uns 30 cm na direção delas: refaça as barras e as folhas (a barra de cima pedida só em parte no apoio parava logo depois do eixo do pilar, sem gancho e sem ancoragem; agora vai à face de fora com gancho)"),
        new(1520, 54, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template is "Gusset" or "Brace" or "Crossing").Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "cartelas parafusadas de cantoneira (simples ou 2L costas com costas): gere-as de novo (a linha de furos ficava no centroide da cantoneira, perto do dorso, e a porca batia na outra aba; agora vai no meio da aba ligada)"),
        new(1522, 54, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template == "Gusset").GroupBy(c => c.Node).Where(g => g.Count() > 1).Select(g => new EntityRef(EntityKind.Node, g.Key)), "mãos-francesas opostas no mesmo nó do banzo (cada uma com a sua cartela): gere-as de novo (a aba de fora de uma cantoneira entrava na cartela da outra; agora cada ponta recua até a bissetriz e cada cartela é aparada nela)"),
        new(1524, 54, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material)).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes de concreto: refaça as barras e as folhas (na borda que a laje vizinha cobre só em parte, o resto da borda ficava sem o negativo de borda, só com a malha; e a ponta das barras na viga estreita sem laje do outro lado, a primeira barra junto da borda e o gancho da região maciça ficavam abaixo do cobrimento)"),
        new(1526, 54, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template == "Gusset").GroupBy(c => c.Node).Where(g => g.Count() > 1).Select(g => new EntityRef(EntityKind.Node, g.Key)), "mãos-francesas opostas no mesmo nó do banzo: verifique de novo (a cartela aparada na bissetriz deixa a solda no apoio fora da linha da força, e agora a solda leva também o momento N·e)"),
        new(1527, 54, m => m.Connections.OfType<GenericConnection>().GroupBy(c => c.Node).Where(g => g.Count() > 1 && g.Any(c => c.Template == "Gusset")).Select(g => new EntityRef(EntityKind.Node, g.Key)), "cartela no mesmo nó de outra ligação: verifique de novo (a cartela que atravessa uma barra cortada pela outra ligação, como a da mão-francesa no vão do banzo U sobre as barras da treliça, passava; agora reprova como não montável)"),
        new(1530, 57, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas de concreto com torção: refaça as barras e as folhas (os estribos e as barras automáticos saíam só da cortante e da flexão, sem o aço de torção que a verificação calculava, e nada avisava; agora ele entra, com barras nas laterais, e a torção pequena que é desprezada sai dita no memorial)"),
        new(1532, 57, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material)).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes de concreto: refaça as barras e as folhas (borda apoiada por várias vigas seguidas, nenhuma com a metade da borda sozinha, saía como borda livre: sem o negativo de borda, só com a malha)"),
        new(1533, 57, BeamsEndingAtColumns, "vigas de concreto com pilar na ponta da corrida: verifique de novo e refaça as barras e as folhas (em pilar estreito a barra de baixo não ancorava, e só a tela de detalhamento mostrava; agora grampos em U completam a ancoragem, mais barras vão até o apoio onde eles não bastam, e a que não fecha reprova a viga no resumo e no memorial)"),
        new(1534, 54, m => m.Connections.OfType<GenericConnection>().GroupBy(c => c.Node).Where(g => g.Any(c => c.Template == "Gusset") && g.Any(c => c.Template == "ChannelJoint")).Select(g => new EntityRef(EntityKind.Node, g.Key)), "mão-francesa no banzo U com as barras da treliça encaixadas no mesmo nó: gere de novo (a cartela no vão entre as abas atravessava as pontas delas; agora ela vai embaixo da alma do U)"),
        new(1537, 57, ContinuousOnSimpleSupports, "vigas de concreto contínuas sobre apoios simples, sem pilar: verifique de novo e refaça as barras (o momento positivo podia ficar abaixo do que o vão tem com engastamento nos apoios internos, o mínimo da NBR 6118, 14.6.6.1)"),
        new(1539, 57, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas de concreto com torção: refaça as barras e as folhas (as barras laterais terminavam retas no nó, sem ancorar no apoio; agora seguem pelos apoios da linha de vigas e fecham em U nas pontas)"),
        new(1540, 57, WallOrSlenderColumns, "pilares-parede e pilares com esbeltez acima de 90: verifique de novo (com momentos de sinais contrários nas pontas, o momento total podia ficar abaixo do momento mínimo com 2ª ordem da NBR 6118, 11.3.3.4.3 e 15.3.2)"),
        new(1540, 57, DeepBeams, "vigas-parede de concreto: verifique de novo (o tirante saía até 20 % menor, com o braço de alavanca de viga esbelta)"),
        new(1541, 57, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed, TwoWay: true }).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes nervuradas em duas direções: verifique de novo e refaça as barras e as folhas (as nervuras de cima podiam ficar com até 5 % menos aço, sem a altura útil da segunda camada; e a direção de menor momento levava o aço da outra, agora cada uma com o seu)"),
        new(1549, 58, m => m.Analysis is { ConstructionSequence: true, PDelta.Enabled: true } && m.LoadCases.Any(c => c.Nature == LoadNature.Permanent) ? m.Members.Select(x => new EntityRef(EntityKind.Member, x.Id)) : [], "prédios com efeito construtivo e P-Delta ligados: calcule e verifique de novo (as combinações com P-Delta saíam sem o efeito construtivo, e o momento de vigas e pilares podia ficar menor, mais nos andares de cima)"),
        new(1550, 58, BeamsEndingAtBeams, "vigas de concreto que terminam em outra viga, sem pilar no nó: verifique de novo e refaça as barras e as folhas (as barras paravam antes do eixo da viga que apoia, sem ancorar, e nada avisava; agora vão à face de fora dela, a ancoragem é verificada e a que não fecha reprova a viga)"),
        new(1552, 58, Concrete, "consolos e dentes Gerber: verifique de novo (faltava o coeficiente adicional 1,2 da NBR 6118, 22.2; e a biela do dente ia só até a face da viga, não até a armadura de suspensão, o que deixava o tirante com perto da metade num exemplo de livro)"),
        new(1566, 58, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares de concreto: verifique de novo e refaça as barras e as folhas (a flexo-compressão punha 8 barras a cobrimento + 1,5 cm; com φ 25 e estribo φ 6,3 elas ficam a cobrimento + 1,9 cm e o aproveitamento saía até uns 5 % menor; agora a verificação usa as barras e o estribo do detalhamento, no lugar deles, e as automáticas sobem até passar)"),
        new(1569, 58, m => BeamsEndingAtColumns(m).Concat(BeamsEndingAtBeams(m)), "vigas de concreto com pilar ou viga de apoio na ponta da corrida: verifique de novo e refaça as barras e as folhas (a ancoragem na ponta contava a dobra da barra de cima duas vezes, uns 3φ, e a força na face do apoio saía sem o diagrama decalado e, em cima, sem a torção: até uns 12 % menos aço ancorado do que o necessário)"),
        new(1570, 58, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column
            && Side(x, larger: false) - 0.06 > Math.Min(0.6 * (Side(x, larger: true) - 0.05), 0.35)).Select(x => new EntityRef(EntityKind.Member, x.Id)),
            "vigas largas de concreto: verifique de novo e refaça as barras e as folhas (o estribo saía sempre com 2 ramos, sem conferir a distância máxima entre eles na largura; agora sai com 4 ou mais onde a NBR 6118, 18.3.3.2, pede, e o gravado com ramos afastados demais reprova; quem gravou 4 ramos tinha só o estribo de fora na lista de ferros e nas folhas)"),
        new(1572, 58, m => m.Foundations.Where(f => f.IsSloped && f.Kind == FoundationKind.Footing).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas piramidais: verifique de novo (quando a base descola, a face de cima da aba era conferida como se a sapata tivesse a altura cheia na largura toda; com as rampas, o módulo da seção cai para perto da metade, e agora a conta usa a seção real)"),
        new(1573, 58, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)),
            "vigas de concreto: verifique de novo e refaça as barras e as folhas (a altura útil contava as barras a cobrimento + 1,5 cm da face ou só a 1ª camada; com bitola grossa ou em mais de uma camada, podia faltar aço sem aviso; as barras automáticas também não somavam a tração normal nem a armadura de compressão; agora valem os centros reais das barras, e a armadura mínima não se soma mais à parte da tração)"),
        new(1578, 58, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)),
            "pilares de concreto: refaça as barras e as folhas, e as das fundações deles (o traspasse das esperas contava só compressão e a bitola do lance de baixo; onde o momento traciona as barras no pé do lance de cima, comum nos últimos pavimentos, ele saía curto, de 21 para até uns 90 cm com φ 10 num prédio de teste, e barras finas de baixo podiam não cobrir a armadura pedida em cima; agora valem a maior bitola e a tração, as barras automáticas de baixo cobrem a armadura de cima e, nas gravadas que não cobrem, saem esperas próprias com a bitola de cima)"),
        new(1582, 58, BeamsMeetingOffColumns, "vigas de concreto em balanço com outra viga chegando na ponta (sacadas com viga de borda): verifique de novo a flecha (a ponta era tomada como apoio e a flecha saía contra a corda, quase zero; agora vale o balanço inteiro até o apoio)"),
        new(1582, 58, BeamsMeetingOffColumns, "vigas de concreto que apoiam a ponta de outra: verifique de novo e refaça as barras e as folhas (a armadura de suspensão era cobrada da viga que passa no nó mesmo quando é ela que se apoia na outra, e a que recebe a carga ficava sem aviso; agora o sentido da força diz qual delas apoia)"),
        new(1582, 58, m => Members(m, IsConcrete).Where(r => m.FindMember(r.Number) is { } x && m.EffectiveDesign(x).Role == MemberRole.Column), "pilares de concreto retangulares com torção (viga excêntrica ou em balanço no pilar): verifique de novo e refaça as barras e as folhas (a torção do pilar não era verificada nem avisada; agora entra nas bielas com a cortante, nos estribos e nas barras, e no pilar circular fica como pendência)"),
        new(1587, 58, m => m.Foundations.Where(f => f.Kind == FoundationKind.PileCap && f.Piles is { Count: >= 2 }).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "blocos sobre estacas com momento, pilar tracionado ou estacas a mais de três alturas do bloco: verifique de novo e refaça as barras e as folhas (a estaca tracionada no ELU passava sem aviso no bloco em polígono regular, e a armadura de suspensão não era pedida; agora saem as barras de cima, a armadura da estaca que sobe ao topo e os estribos de suspensão. Nos outros arranjos, a malha era conferida com a combinação de maior tensão na biela, que nem sempre é a de maior tração)"),
        new(1589, 58, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares retangulares de concreto com barras no meio da face e viga chegando nela: verifique de novo e refaça as barras e as folhas onde a armadura mudar (essas barras saem do centro para a barra da viga passar, e a flexo-compressão, a envoltória da tela e o espaçamento contavam com elas no centro; num prédio de teste a resistência caiu até 4,4 % e um dos 144 lances deixou de atender; agora valem as posições em que as barras são montadas, nos dois sentidos de cada momento)"),
        new(1591, 58, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares de concreto com barras a mais no lance de cima, ou com bitola ou seção que muda de um lance para o outro: verifique de novo e refaça as barras e as folhas onde a armadura mudar (o limite de 8 % de Ac na emenda contava só o dobro das barras do próprio lance, sem as do lance de baixo e as esperas próprias; num prédio de teste, uma troca de barras chegou a 8,95 % sem aviso. A soma agora é verificada, e o que o detalhamento do pilar não fecha reprova no resumo e no memorial, não só na tela de detalhamento)"),
        new(1586, 58, m => Members(m, IsConcrete), "vigas de concreto em balanço com outro vão depois do apoio, ou com viga na ponta: verifique de novo a flecha (só 15 % do balanço entrava como trecho de momento negativo, e a fissuração do resto era medida pelo momento positivo, quase nulo; agora vale o trecho negativo do diagrama, e a flecha pode dobrar)"),
        new(1586, 58, m => Members(m, IsConcrete), "vigas de concreto com torção e barras grossas ou cobrimento grande: verifique de novo e refaça as barras e as folhas (o centro da barra do canto era tomado a 4,5 cm da face; quando ele fica mais dentro, a área da seção vazada de torção é menor e pode faltar aço; agora vale a barra do detalhamento)"),
        new(1592, 59, m => m.Foundations.Where(f => f.Kind == FoundationKind.EdgeFooting).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas de divisa com viga alavanca: refaça a viga (a cortante mostrada era só a do vão, R1d − N1d; dentro da sapata, junto à face interna do pilar de divisa, ela é várias vezes maior, 410 contra 79 kN num exemplo de livro, e os estribos podiam faltar; agora a verificação tem os dois trechos, com a seção e as barras gravadas)"),
        new(1593, 59, Continued, "vigas de concreto divididas em mais de uma barra (por pilar que nasce nela, por viga que se apoia nela ou pela malha da laje): verifique de novo a flecha (cada barra era medida entre as próprias pontas e comparada com ℓ/250 do próprio trecho, mesmo unidas em peça; agora vale o vão entre os apoios)"),
        new(1593, 59, OnBeams, "vigas de concreto com pilar que nasce nelas: verifique de novo e refaça as barras (o pilar só para cima contava como apoio: o vão da instabilidade lateral e o da redistribuição saíam curtos, a armadura de suspensão da viga que chega ali não era avisada, e o trecho curto podia sair como viga-parede, não verificado)"),
        new(1593, 59, m => m.Analysis.Imperfection is { } s && (Math.Abs(s.Y) > 1e-9 || s.X < 0) ? m.Members.Where(Upright).Select(x => new EntityRef(EntityKind.Member, x.Id)) : [], "projetos calculados com desaprumo em Y, em −X ou na diagonal: calcule e verifique de novo (o pilar inclinado mudava de eixos locais e entrava com a seção girada, 90° com o desaprumo em Y, no concreto e no aço)"),
        new(1593, 59, m => m.Analysis.Imperfection is null ? [] : Plates(m), "lajes de projetos calculados com desaprumo: verifique de novo a flecha (as vigas eram procuradas na posição inclinada e não apareciam: a flecha total saía até a metade; as regiões maciças também não eram vistas)"),
        new(1596, 59, m => m.Foundations.Where(f => f.Kind is FoundationKind.EdgeFooting or FoundationKind.CombinedFooting).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas de divisa e associadas: verifique de novo e refaça as barras (a armadura era a da combinação com a biela ou a cortante mais carregada, e não a maior entre as combinações: podia faltar aço, quase 10 % na face de cima de uma associada; agora cada armadura sai pela pior combinação dela)"),
        new(1597, 59, PlacedUnderSlabs, "vigas sob laje com \"Considerar no cálculo\" ligado na disposição da seção: calcule e verifique de novo e refaça as barras (com o topo da viga no nó, a laje virava mesa da viga: parte do momento saía como tração na capa, que ninguém arma, e a viga pedia menos aço; no P-Delta, com vigotas, o cálculo parava)"),
        new(1599, 59, m => m.Foundations.Where(f => f.Kind == FoundationKind.CombinedFooting).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas associadas: verifique de novo e refaça as barras (com largura menor que cinco vezes a altura útil ela é viga e pede ao menos o estribo mínimo, que não era pedido com cortante baixa; e a altura útil não descontava o estribo nem a segunda camada da malha, até uns 10 % menos aço em sapata baixa; agora as barras de cima e os estribos entram na lista de ferros e no desenho)"),
        new(1621, 61, CheckedForFire, "vigas e lajes de concreto com TRRF definido no critério: verifique o incêndio de novo e, com 90 min ou mais, refaça as barras das vigas (na NBR 15200:2024 a sobra de aço não reduz mais o c1 da viga, até 7 mm a menos de exigência; e com 90 min ou mais as negativas da viga contínua ficam mais longas, e a laje contínua ou lisa sem negativa longa usa uma tabela mais exigente)"),
        new(1624, 61, RoundColumns, "pilares circulares de concreto sobre fundação ou em laje sem vigas: verifique de novo a punção, as sapatas e os blocos (o pilar entrava como quadrado de lado igual ao diâmetro, com 27 % a mais de perímetro e de área: a tensão junto ao pilar saía até 22 % menor, e a punção em C', uns 10 %)"),
        new(1624, 61, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed, TwoWay: true }).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes nervuradas em duas direções: verifique de novo e refaça as barras onde a armadura mudar (a laje equivalente tinha o efeito de Poisson de uma maciça, que as nervuras não têm, e a flecha elástica saía uns 15 % menor que a da grelha das nervuras; em painel retangular o momento do vão menor também saía uns 6 % menor, com lados 1:1,5, e o do vão maior, a mais)"),
        new(1623, 61, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is { Type: SlabType.Ribbed } or { Type: SlabType.Lattice or SlabType.PrecastJoist, PinnedRibs: false })
            .Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes nervuradas, treliçadas e de vigota contínua: verifique de novo e refaça as barras (nas nervuras em uma direção a cortante saía cerca de um terço menor, sem a parte da capa; a malha da mesa ficava abaixo de 0,9 cm²/m; com entre-eixo acima de 65 cm a mesa não era verificada; e barras de baixo podiam sair sobrepostas em nervura estreita)"),
        new(1625, 61, ShortBeams, "vigas-parede de concreto (vão menor que duas ou três vezes a altura): verifique de novo e refaça as barras (as barras automáticas eram as de viga esbelta, até uns 20 % menos aço que o tirante da verificação, e a armadura gravada não era comparada com ele; agora o tirante vai inteiro aos apoios, com a malha das duas faces, e a viga-parede contínua, que o programa não calcula, sai sem barras)"),
        new(1625, 61, BeamsMeetingOffColumns, "vigas de concreto que apoiam outras vigas fora dos pilares: verifique de novo e refaça as barras (os estribos automáticos não incluíam a suspensão, só avisada em nota, e com estribos gravados o aço da torção contava como sobra para ela; agora os estribos junto do apoio já saem com ela)"),
        new(1626, 61, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares retangulares de concreto: verifique de novo e refaça as barras onde os estribos mudarem (os estribos automáticos saíam só da bitola das barras e da torção: a armadura da cortante, e a mínima da seção que fissura, apareciam na verificação e não chegavam às barras)"),
        new(1626, 61, m => m.Members.Where(x => IsConcrete(x.Material)).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas e pilares de concreto com tração (tirantes, vigas presas a lajes ou a pórticos com vento): verifique de novo e refaça as barras onde os estribos mudarem (na seção toda tracionada a norma não conta a parcela Vc do concreto, e ela era somada: faltava estribo)"),
        new(1626, 61, ContinuousConcreteBeams, "vigas contínuas de concreto com sobrecarga maior que a carga permanente, ou acima de 5 kN/m²: alterne a sobrecarga entre os vãos (o programa a punha em todos ao mesmo tempo, sem avisar, e o momento positivo do vão podia sair menor)"),
        new(1626, 61, m => m.Members.Where(x => IsConcrete(x.Material) && x.Section.Name.Contains("mesa", StringComparison.Ordinal)).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas T e L de concreto: verifique de novo (a ligação entre a mesa e a alma, 18.3.7, não era verificada: bielas na mesa e armadura transversal, pelo menos 1,5 cm²/m)"),
        new(1627, 61, BeamsEndingAtColumns, "vigas de concreto que terminam em pilar da largura delas e pilares do último lance, com barras de 12,5 mm ou mais: verifique de novo e refaça as barras onde a ancoragem não fechar (o gancho tinha sempre α = 0,7, que a NBR 6118, 9.4.2.5, só dá com cobrimento de 3φ ao lado dele; as barras dos cantos, com 3 cm, não o têm)"),
        new(1630, 61, m => m.Connections.Where(c => c is SpliceConnection or ShearPlateConnection).Select(c => new EntityRef(EntityKind.Node, c.Node)).Concat(Templated(m, "IStub")).Distinct(), "emendas com talas e chapas de cisalhamento com força normal: verifique de novo (nas duas talas da alma da emenda faltavam a flexão com o momento da alma somada à força normal e o rasgamento em bloco; na chapa de cisalhamento, o rasgamento em bloco da chapa e da alma da viga pela força normal, e ela somada à flexão)"),
        new(1630, 61, m => Templated(m, "FlyBrace"), "mãos-francesas na mesa inferior da tesoura de perfil I: verifique de novo (junto do ponto de inflexão do momento a NBR 8800:2024, 4.12.3.3, pede o dobro da força e da rigidez do travamento, e a rigidez usa 1,35, não 1/0,75)"),
        new(1630, 61, m => Members(m, x => Is(x, MaterialKind.Timber)), "barras tracionadas de madeira: verifique de novo (a esbeltez máxima da peça tracionada, comprimento até 50 vezes a dimensão da seção, NBR 7190-1:2022, 9.3, não era verificada)"),
        new(1628, 61, Concrete, "consolos muito curtos (carga a até metade da altura útil da face) com força horizontal: verifique de novo (o tirante podia sair até uns 10 % menor que o do modelo de bielas)"),
        new(1628, 61, m => m.Connections.Where(c => m.Foundations.Any(f => f.Columns.Any(x => x.Node == c.Node))).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "bases de aço com chumbador tracionado ou levando a cortante, ou com dente de cisalhamento, e a fundação no modelo: verifique de novo (a cabeça do chumbador, o rompimento lateral junto à borda e a quebra da borda do concreto pela cortante, do dente ou dos chumbadores, não eram verificados)"),
        new(1629, 61, m => m.Members.Where(x => x.OffsetAtStart.Length > 1e-3 || x.OffsetAtEnd.Length > 1e-3).Select(x => new EntityRef(EntityKind.Member, x.Id)), "barras com trecho rígido na ponta: refaça a flambagem e o P-Delta (o trecho rígido entrava sem o momento de 2ª ordem do esforço normal, e a carga crítica saía até 6 % alta)"),
        new(1631, 61, m => m.Members.Where(x => x.Behavior == MemberBehavior.Frame).Select(x => new EntityRef(EntityKind.Member, x.Id)), "flambagem do modelo inteiro com barras: refaça a análise (o fator de carga crítica só via o esforço normal, e a flambagem lateral e a torção das barras ficavam de fora; sem os travamentos no modelo ele pode cair muito)"),
        new(1634, 61, m => Members(m, IsConcrete), "vigas e pilares curtos de concreto (até duas vezes a altura) com torção: verifique de novo (nesse trecho a NBR 6118, 17.5.1.2, limita a cortante a 70 % da resistência das bielas, e o limite não era verificado)"),
        new(1634, 61, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares de concreto com emenda no pé: refaça as barras e as folhas de pilar (faltavam os estribos a mais nos terços extremos da emenda, NBR 6118, 9.5.2.4: os ramos somam ali a força de uma barra emendada)"),
        new(1633, 61, ColumnsWithPinnedBeams, "pilares de concreto que recebem viga rotulada: verifique de novo (a reação entrava no eixo do pilar, sem o momento da excentricidade do apoio e sem aviso)"),
        new(1638, 61, ContinuousConcreteBeams, "vigas contínuas de concreto com barras emendadas: refaça as barras e as folhas de viga (faltavam os estribos a mais nos terços extremos das emendas, NBR 6118, 9.5.2.4)"),
        new(1638, 61, m => m.Plates.Any(p => p.System is { PinnedRibs: true }) ? m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)) : [], "vigas de concreto paralelas a vigotas biapoiadas: verifique de novo e some a faixa de laje da nota (a parte da carga que a capa leva a elas, uns 12 % da laje por viga no painel quadrado, ficava fora sem aviso)"),
        new(1639, 61, BeamsEndingAtColumns, "vigas de concreto que acabam em pilar e pilares do último lance: verifique de novo e refaça as barras e as folhas (a barra tracionada que dobra no nó saía com o pino do gancho, 5φ ou 8φ, e a NBR 6118, 18.2.2, pede 15φ com o aço em fyd, na proporção da tensão; em pilar estreito a dobra pode não caber)"),
        new(1639, 61, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares de concreto com cortante acima de Vc ou com torção: verifique de novo e refaça as barras (os estribos seguiam só os limites de pilar, e a NBR 6118, 18.4.3, pede também o passo das vigas)"),
        new(1639, 61, m => Members(m, IsConcrete), "vigas e pilares de concreto com estribo de 12,5 mm: refaça as barras e as folhas (o pino da dobra saía com 4φ, e a Tabela 9.2 da NBR 6118 pede 5φ)"),
        new(1640, 61, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && (p.System is null || p.System.Type == SlabType.Solid)).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes maciças de concreto com borda livre ou abertura, ou com barra maior que a comercial: refaça as barras e as folhas (faltava o U da Figura 20.1 da NBR 6118, item 20.2, e a barra comprida saía inteira, sem o traspasse e a armadura transversal de 9.5.2)"),
        new(1640, 61, m => m.Foundations.Any(f => f.Kind == FoundationKind.PileCap) ? m.Foundations.Where(f => f.Kind == FoundationKind.PileCap).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)) : [], "blocos sobre estacas: refaça as barras e as folhas (faltava a malha de distribuição com 20 % dos tirantes em cada direção, NBR 6118, 22.7.4.1.2)"),
        new(1632, 61, m => m.Connections.Where(c => c.SupportingMember != 0).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "ligações com pouca força: verifique de novo (a força mínima não era aplicada; agora é 45 kN no perfil laminado ou soldado, NBR 8800:2024, 6.1.5.2, menos na terça e no tirante redondo, e metade da resistência axial da barra no formado a frio, NBR 14762:2010, 10.1-a)"),
        new(1645, 61, m =>
        {
            var beams = m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Beam).SelectMany(x => new[] { x.Start.Id, x.End.Id }).ToHashSet();
            return m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && beams.Contains((x.End.Z >= x.Start.Z ? x.End : x.Start).Id)).Select(x => new EntityRef(EntityKind.Member, x.Id));
        }, "pilares de concreto com vigas engastadas no topo: verifique de novo e, no último lance, refaça as barras e as folhas (o nó viga–pilar não era verificado, nem ganhava estribos ou barras inclinadas no canto de cobertura, NBR 6118, 21.4)"),
        new(1647, 61, m =>
        {
            var slabs = m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && (p.System is null || p.System.Type == SlabType.Solid)).ToList();
            var framed = m.Members.Where(x => m.EffectiveDesign(x).Role != MemberRole.Column).SelectMany(x => new[] { x.Start.Id, x.End.Id }).ToHashSet();
            return slabs.Count == 0 ? [] : m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).SelectMany(x => new[] { x.Start, x.End }).Distinct()
                .Where(n => !framed.Contains(n.Id) && slabs.Any(p => Results.SlabChecks.OnPlane(p, n))).Select(n => new EntityRef(EntityKind.Node, n.Id));
        }, "lajes de concreto direto sobre pilares de borda ou de canto: verifique de novo e refaça as barras e as folhas de laje (com o momento invertido pelo vento, a punção descontava a excentricidade em vez de somar; e as barras de cima junto aos pilares saíam pelo pico do nó, quase sempre a mais)"),
        new(1649, 61, m =>
        {
            var slabs = m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is { Type: not SlabType.Solid }).ToList();
            var framed = m.Members.Where(x => m.EffectiveDesign(x).Role != MemberRole.Column).SelectMany(x => new[] { x.Start.Id, x.End.Id }).ToHashSet();
            return slabs.Count == 0 ? [] : m.Members.Where(x => m.EffectiveDesign(x).Role == MemberRole.Column).SelectMany(x => new[] { x.Start, x.End }).Distinct()
                .Where(n => !framed.Contains(n.Id) && slabs.Any(p => Results.SlabChecks.OnPlane(p, n))).Select(n => new EntityRef(EntityKind.Node, n.Id));
        }, "lajes nervuradas ou treliçadas direto sobre pilares, sem viga no nó: verifique de novo e refaça as barras e as folhas de laje (a punção não era verificada nem avisada)"),
        new(1652, 61, m =>
        {
            static double Fck(Material x) => ConcreteMemberDesigner.FckOf(x) ?? double.PositiveInfinity;
            var around = m.Members.Where(x => ConcreteMemberDesigner.IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column).Select(x => Fck(x.Material))
                .Concat(m.Plates.Where(p => p.Kind == PlateKind.Slab && ConcreteMemberDesigner.IsConcrete(p.Material)).Select(p => Fck(p.Material)))
                .Concat(m.Foundations.Select(f => f.Fck / 1000)).DefaultIfEmpty(double.PositiveInfinity).Min();
            return m.Members.Where(x => ConcreteMemberDesigner.IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && ConcreteMemberDesigner.FckOf(x.Material) > 1.17 * around)
                .Select(x => new EntityRef(EntityKind.Member, x.Id));
        }, "pilares de concreto mais forte que o do piso ou da fundação: verifique de novo e refaça as barras e as folhas de pilar (o nó no concreto do piso e o contato com a sapata ou o bloco não eram verificados nem avisados)"),
        new(1653, 61, DeepBeams, "vigas-parede de concreto: verifique de novo e refaça as barras e as folhas (com mesa, seção T ou L, elas passavam pela conta de viga esbelta, sem aviso, e o tirante e a malha saíam a menos; nas ligadas a pilares, a barra de cima do momento no apoio não usava o braço de viga-parede)"),
        new(1654, 61, HoledFlanges, "vigas e pilares de aço com furos de ligação nas mesas: verifique de novo (a mesa tracionada com furos perde momento resistente fora da emenda, NBR 8800:2024, 5.4.2.6)"),
        new(1658, 61, Steel, "barras de aço que travam pilares, banzos e vigas (terças, vigas, escoras e tirantes): verifique de novo (a força de contenção, 1% da compressão e 2% de M/h_o da peça travada, não era verificada, NBR 8800:2024, 4.12)"),
        new(1660, 61, m => Members(m, x => Is(x, MaterialKind.Timber)), "barras de madeira de telhado e que travam pilares, banzos e vigas: verifique de novo (a força de 1 kN de obra em terças e caibros, NBR 7190-1:2022, 10.2.1, e a do contraventamento das peças comprimidas, 6.6, não eram verificadas)"),
        new(1662, 61, m => m.Connections.OfType<ShearPlateConnection>().Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "ligações com chapa de cisalhamento: verifique de novo as chapas a mais de 89 mm do apoio (espessura máxima, flambagem e torção da chapa não eram verificadas) e as com força normal (o rasgamento era visto para a cortante e para a normal em separado)"),
        new(1661, 61, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { Type: SlabType.Solid } && IsConcrete(p.Material) && p.Thickness < 0.19 - 1e-9
            && Results.SlabChecks.Overhangs(m, p).Count > 0).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes maciças de concreto em balanço (sacadas) com menos de 19 cm, também as lançadas na mesma placa da laje: verifique de novo e refaça as barras e as folhas de laje (os esforços não levavam o γn da NBR 6118:2023, 13.2.4.1, de até 1,45, e a espessura abaixo de 10 cm passava sem aviso)"),
        new(1663, 61, m => m.Connections.OfType<ShearPlateConnection>().Where(c => c.Face != SupportFace.ColumnFlange).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "ligações com chapa de cisalhamento na alma do pilar ou da viga de apoio e força normal na viga: verifique de novo (a flexão da alma do apoio, puxada ou empurrada pela chapa, não era verificada)"),
        new(1665, 61, m => m.Members.Where(x => m.EffectiveDesignOptions(x).ContainsKey(Reacao.Codes.Design.CompositeBeamKeys.SlabThickness)).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas mistas: verifique de novo e confira na ficha a armadura da laje que cruza a viga (o cisalhamento longitudinal da laje, NBR 8800:2024, L.5.3.4, não era calculado, nem quando o concreto não o resiste)"),
        new(1665, 61, m => m.Connections.Where(c => c is SpliceConnection or GenericConnection { Template: nameof(Reacao.Connections.Model.BracingTemplates.Gusset) }).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "diagonais em perfil I emendadas na cartela e emendas de viga ou pilar: verifique de novo (o calço entre a alma e a cartela, 6.5.7.2, a pega acima de 5 diâmetros, 6.3.7, e a ligação longa, 6.3.8, não reduziam os parafusos, NBR 8800:2024)"),
        new(1667, 61, m => m.Members.Where(x => IsConcrete(x.Material) && ConcreteMemberDesigner.HasFlange(x) && m.EffectiveDesign(x).Role != MemberRole.Column)
            .Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas de concreto de seção T ou L com momento negativo: verifique de novo e refaça as barras e as folhas de viga (a armadura mínima de cima contava só a alma, sem a mesa tracionada, NBR 6118:2023, 17.3.5.2.1)"),
        new(1667, 61, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { Type: SlabType.Solid } && IsConcrete(p.Material) && p.Thickness < 0.19 - 1e-9
            && Results.SlabChecks.PastColumns(m, p).Count > 0).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes lisas com menos de 19 cm que passam dos últimos pilares: verifique de novo e refaça as barras e as folhas de laje (o trecho em balanço não levava o γn da NBR 6118:2023, 13.2.4.1)"),
        new(1676, 62, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is null or { Type: SlabType.Solid } && IsConcrete(p.Material) && p.Thickness < 0.16 - 1e-9).Select(p => new EntityRef(EntityKind.Plate, p.Id)),
            "lajes maciças de concreto com menos de 16 cm: refaça as barras e as folhas de laje (na borda apoiada o negativo ficava com 1φ a 6φ retos depois da dobra, e o gancho de ângulo reto da NBR 6118:2023, 9.4.2.3, pede 8φ; agora sai semicircular)"),
        new(1676, 62, m => m.Foundations.Where(f => f.IsSloped).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)),
            "sapatas piramidais: refaça as barras e as folhas de fundação (o gancho da malha parava na altura da borda com menos de 8φ retos, NBR 6118:2023, 9.4.2.3; agora sai semicircular)"),
        new(1676, 62, BeamsEndingAtColumns, "vigas de concreto que acabam em pilar com barras de cima em duas camadas: verifique de novo e refaça as barras e as folhas (as camadas dobram no mesmo plano, e a NBR 6118:2023, 18.2.2, multiplica o pino pelo número delas)"),
        new(1676, 62, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares de concreto com emenda ou esperas da fundação: refaça as barras e as folhas de pilar e de fundação (faltava o estribo a até 4φ além da ponta de baixo das barras emendadas, NBR 6118:2023, 9.5.2.4.2)"),
        new(1684, 62, m => Plates(m, IsConcrete), "lajes e paredes de concreto com barras de 5 mm: verifique de novo e refaça as barras e as folhas (o fio de 5 mm é CA-60, com a aderência η1 = 1,00 da NBR 6118:2023, Tabela 8.2, e era contado com a do CA-50, 2,25: a ancoragem e o traspasse saíam com 37 % do comprimento e a abertura de fissuras com 44 % do valor)"),
        new(1692, 62, BeamsMeetingOffColumns, "vigas de concreto que se apoiam em outras vigas fora dos pilares: verifique de novo (onde a viga de apoio é mais baixa ou acaba no nó, a ancoragem das barras de baixo saía atendida sem ter sido calculada, NBR 6118:2023, 18.3.2.4.1; agora fica pendente ou é conferida)"),
        new(1693, 62, ColumnsHeldByBeams, "pilares de concreto que acabam em viga alinhada com o topo deles ou que nascem em viga: verifique de novo e refaça as barras e as folhas (as barras de cima acabavam retas, sem conferir a ancoragem, e as esperas do pé não eram verificadas nem saíam no desenho e na lista, NBR 6118:2023, 9.4.2.1 e 9.4.2.5)"),
        new(1693, 62, m => m.Foundations.Where(f => f is { Kind: FoundationKind.EdgeFooting, LeverBeam: not null, SoilFriction: not null }).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas de divisa com viga alavanca e atrito da base gravado: verifique de novo o deslizamento (o empuxo que a viga, engastada no pilar, faz na base não entrava)"),
        new(1693, 62, m => m.LoadCases.Any(c => c.Nature == LoadNature.Wind) ? m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column).Select(x => new EntityRef(EntityKind.Member, x.Id)) : [], "pilares de concreto em projeto com vento: verifique de novo (o deslocamento horizontal pelo vento não era verificado nem avisado: H/1700 no total e Hi/850 entre pavimentos, NBR 6118:2023, Tabela 13.3)"),
        new(1699, 62, SlabsOverManySpans, "lajes sobre pilares com mais de um vão na mesma placa: verifique de novo a flecha (o limite ℓ/250 usava o lado da placa inteira, e não o vão entre os pilares: 112 mm no lugar de 28 mm numa placa de 4 vãos de 7 m, NBR 6118:2023, 13.3)"),
        new(1699, 62, SolidRegions, "lajes nervuradas com região maciça sobre o pilar: verifique de novo a flexão, a punção e as fissuras dela (com mais armadura do que cabe em φ20 a cada 8 cm, a região saía como atendida e a punção contava a armadura pedida, e não a que cabe; a fissura em cima da região não era verificada)"),
        new(1699, 62, CatalogForms, "lajes nervuradas com cubeta do catálogo: verifique de novo o cortante, o incêndio e as barras das nervuras (valia a largura média da nervura, e não a menor, NBR 6118:2023, 19.4.1: até 42 % a mais de resistência ao cortante)"),
        new(1699, 62, BeamsOffTheMesh, "lajes com a borda a milímetros do eixo da viga ou com viga torta em planta: calcule e verifique de novo a laje, as vigas e os pilares (a laje ficava solta da viga, sem aviso: a viga saía com até metade do momento)"),
        new(1703, 63, FreeTops, "pilares de concreto com o topo sem viga nem laje em alguma direção: verifique de novo e refaça as barras (a flambagem usava ℓe = ℓ, e não 2ℓ, NBR 6118:2023, 15.6: pilar de 25 × 60 com 13,90 m, λ = 385, saía como atendido, e um de 6 m pede 4 vezes o aço)"),
        new(1703, 63, SolidRegions, "lajes nervuradas em duas direções com região maciça: verifique de novo e refaça as barras (o momento de cima da nervura era lido no centro da casca, e não na borda do maciço: 26 no lugar de 35 kN·m por nervura; e a cortante da região maciça muda com a malha: com malha grossa sai uma pendência)"),
        new(1704, 63, m => Reacao.Core.Preprocessing.AnalysisModel.ColumnsToBeamAxis(m).Where(x => !x.Beside).Select(x => new EntityRef(EntityKind.Node, x.Node)), "lajes de concreto sobre pilar fora do eixo da viga, mas na largura dela: calcule e verifique de novo a laje, as vigas e os pilares (a laje ficava presa ao pilar e à viga ao lado, um binário que não existe: numa viga de fachada, 436 no lugar de 77 kN de cortante, e o momento do meio da laje até 16 % menor)"),
        new(1710, 63, m => m.Members.Where(x => x.WarpingRestraint != WarpingRestraint.None).Select(x => new EntityRef(EntityKind.Member, x.Id)), "barras com o empenamento impedido e torque no vão: calcule e verifique de novo (o torque se dividia entre as pontas pela distância, como sem empenamento: com o torque a L/4 de uma W14×68 de 3,45 m, a ponta perto dele levava 0,75 do torque em vez de 0,84)"),
        new(1723, 64, m => Reacao.Core.Preprocessing.AnalysisModel.ColumnsToBeamAxis(m).Where(x => x.Beside).Select(x => new EntityRef(EntityKind.Node, x.Node)), "lajes de concreto sobre pilar encostado na viga, com o nó dele além da largura dela: calcule e verifique de novo a laje, as vigas e os pilares (a laje ficava presa ao pilar e à viga ao lado, um binário que não existe: numa nervurada, 1,81 no lugar de 0,82 de aproveitamento na cortante)"),
        new(1736, 64, RotatedRibs, "lajes de concreto nervuradas em duas direções, ou com fator de torção, com as nervuras (ou as barras) giradas em relação ao contorno: calcule e verifique de novo e refaça as barras (a laje era calculada como se as nervuras seguissem a malha: num painel de 8 × 8 m com elas a 45°, flecha de 17,9 no lugar de 9,8 mm e os momentos de cada direção de outro modelo)"),
        new(1736, 64, m => m.Plates.Where(p => p.System is { Type: SlabType.Ribbed, TwoWay: true }).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes de concreto nervuradas em duas direções: verifique de novo e refaça as barras (a tração no plano da laje não entrava na armadura nem baixava a cortante resistente: num prédio com nervuradas, a barra de cima da nervura sobe até um terço; nas maciças medidas, no máximo 2 %)"),
        new(1717, 65, Wind, "vento gerado: gere de novo e verifique terças, longarinas e pilares do vão da ponta (o pano levava a média das zonas, e a faixa de borda, EG na cobertura e A1/B1 nas paredes, saía diluída: no galpão IBLab da v1.0, terças da ponta com 10 % a mais de sucção na envoltória, e até 1,8 vez num caso só)"),
        new(1716, 65, m => m.Connections.Where(c => c is ColumnBaseConnection || m.Foundations.Any(f => f.Columns.Any(x => x.Node == c.Node))).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "bases de aço com chumbadores: verifique de novo e, nas de 6 ou 8 chumbadores, dimensione de novo (o espaçamento e a borda mínimos do ACI 318-19, 17.9.2, não eram verificados, e em placa estreita o dimensionamento automático podia pôr chumbadores de 19 mm a 24 mm um do outro)"),
        new(1759, 66, m => m.Connections.OfType<ColumnBaseConnection>().Where(c => c.WeldLeg < 0.008 && c.PlateThickness > 0.019 && m.Members.FirstOrDefault(x => x.Id == c.Column) is { } p && Reacao.Connections.Design.ConnectionChecks.BaseShape(p)?.Tf > 0.019).Select(c => new EntityRef(EntityKind.Node, c.Node)), "bases de pilar com mesa e placa de mais de 19 mm: verifique de novo (o filete do pilar na placa tem 6 mm e a perna mínima da NBR 8800:2024, Tabela 11, é 8 mm; a conta conferia a resistência e não a perna)"),
        new(1712, 66, m => m.Foundations.Where(f => f is { Kind: FoundationKind.EdgeFooting, LeverBeam: not null }).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas de divisa com viga alavanca: verifique de novo os pilares, as vigas e as fundações e refaça as barras dos pilares (o momento que o pilar de divisa e o interno recebem da viga alavanca, NBR 6118:2023, 14.6.7, saía só como aviso, fora da armadura: até 16 kN·m no pé do pilar numa casa)"),
        new(1714, 67, m => m.Foundations.Where(f => f.Kind is FoundationKind.EdgeFooting or FoundationKind.CombinedFooting).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "sapatas de divisa e associadas: verifique de novo e refaça as barras (com o pilar de divisa tracionado, o peso da sapata era comparado só com a tração, sem o braço da viga alavanca: 45 no lugar de 54 kN num exemplo; a sapata invertida, a viga com tração embaixo e a associada com os pilares tracionados ficavam sem verificação; e a fundação do pilar interno não contava o alívio que a viga alavanca traz)"),
        new(1730, 67, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Beam).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas de concreto: verifique de novo e refaça as barras (a tração normal não entrava no ponto de corte das barras nem na ancoragem do apoio de extremidade, que pede (aℓ/d)·Vd + Nd, NBR 6118:2023, 18.3.2.4; e a barra que descia para a segunda camada podia deixar a armadura abaixo da pedida sem aviso)"),
        new(1730, 67, DeepBeams, "vigas-parede com torção: verifique de novo (as bielas não somavam a compressão da torção, NBR 6118:2023, 17.7.2.2, e a viga saía como atendida)"),
        new(1785, 67, ConstrainedSupports, "apoios em nó ligado a corpo rígido, diafragma ou igualdade de graus: calcule e verifique de novo as fundações e o que usa a reação (a força que os nós dependentes passam ao nó apoiado ficava fora da reação, sem aviso: num pórtico com 14 kN horizontais, a soma das reações dava 5,8 kN)"),
        new(1778, 67, m => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && x.Section.Area < 0.036 - 1e-9).Select(x => new EntityRef(EntityKind.Member, x.Id)), "pilares de concreto com menos de 360 cm² de seção: aumente a seção e verifique de novo (a área mínima da NBR 6118:2023, 13.2.3, não era cobrada, e um pilar de 14 × 20 cm passava)"),
        new(1772, 67, m => m.Connections.Count == 0 ? [] : m.Members.Where(x => m.Pieces.Any(p => p.Members.Count > 1 && p.Members.Contains(x.Id)) && Reacao.Connections.Design.PurlinDesign.Section(x) is not null).Select(x => new EntityRef(EntityKind.Member, x.Id)), "barras de perfil formado a frio em peça de mais de um trecho, com ligação na ponta: verifique de novo (na flexo-tração, a ponta ligada do trecho levava a seção bruta, sem os furos nem o C_t, quando o trecho é mais curto que a peça)"),
        new(1772, 67, m => m.Connections.OfType<GenericConnection>().Where(c => c.Template == nameof(Reacao.Connections.Model.BracingTemplates.TubeJoint) && m.Members.FirstOrDefault(x => x.Id == c.SupportingMember) is { } chord && Reacao.Connections.Design.BracingDesign.Section(chord) is { Shape: Reacao.Connections.Design.BraceShape.RectangularTube }).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct(), "nós soldados K, N e X de tubo retangular: verifique de novo (faltavam a normal do banzo no afastamento, com a cortante que ele leva de uma diagonal à outra, e o cisalhamento do banzo entre os pés do nó X; EN 1993-1-8, tabelas 7.10 e 7.11)"),
        new(1746, 67, m => m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && (p.System is { Type: SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist } || p.System is null or { Type: SlabType.Solid } && (p.MeshSize > 0.5 || p.Thickness < 0.19 - 1e-9 && Results.SlabChecks.HangsFromSlab(m, p)))).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes nervuradas e de vigotas: refaça as barras (o comprimento das de cima não seguia o diagrama de momentos: em duas direções parava a 1/4 do vão junto a um pilar, com a zona negativa indo até 4 m, e na nervura contínua de uma direção, a 1/4 do menor lado da laje; nas de uma e duas direções e na barra adicional da vigota, a barra de baixo passava só 4 cm do eixo da viga de borda, sem gancho quando a reta não ancora) e verifique de novo as que têm abertura (a nervura cortada sem viga na borda passava sem aviso); lajes maciças com malha acima de 0,5 m: verifique de novo (a cortante era lida no centro da casca, e não a d do apoio: numa laje de 4 m com malha de 1 m, 20 % menor); sacadas maciças com menos de 19 cm presas noutra laje ou numa parede, sem viga na raiz: verifique de novo e refaça as barras (os esforços não levavam o γn de até 1,45 da NBR 6118:2023, 13.2.4.1, e a espessura abaixo de 10 cm passava sem aviso)"),
        new(1770, 67, IsolatedOneSlope, "coberturas isoladas de uma água com vento gerado: gere o vento de novo e verifique as terças e as vigas (a variação do coeficiente de barlavento a sotavento, NBR 6123:2023, 7.2.1, Tabela 24, virava a média do pano, e a terça do beiral ficava com menos carga que a da tabela)"),
        new(1797, 67, Sheds, "coberturas em shed com vento gerado: gere o vento de novo e verifique (com o vento pelas costas das faces verticais, a água de barlavento passa de −0,20 para −0,65 e a do último tramo de −0,10 para −0,30, pelo túnel virtual)"),
        new(1806, 67, PanelsInsideSlabs, "panos de carga inteiros sobre uma laje, como a base de uma caixa d'água: calcule e verifique de novo a laje e as vigas (a força dependia da malha e podia ficar até 40 % abaixo de carga × área)"),
        new(1798, 67, m => m.Plates.Where(p => p.System is { Type: SlabType.Lattice or SlabType.PrecastJoist }).Select(p => new EntityRef(EntityKind.Plate, p.Id)), "lajes treliçadas e de vigota: escolha o enchimento nas propriedades e verifique de novo a laje e as vigas que a recebem (o peso da lajota não entrava no peso próprio, de 0,5 a 0,9 kN/m² em casa; quem já o lançou como carga deve tirá-lo); a flecha também saía de 8 a 13 % menor"),
        new(1805, 67, m => m.Foundations.Where(f => f.Kind == FoundationKind.PileCap && f.Columns.Count > 0).Select(f => new EntityRef(EntityKind.Node, f.Columns[0].Node)), "blocos sobre estacas: verifique de novo (a ancoragem dos tirantes na estaca, NBR 6118:2023, 22.7.4.1.1, não era conferida, e o bloco flexível, 22.7.1, e a estaca fora do contorno do bloco passavam sem aviso)"),
        new(1792, 67, m => JoistEdgeShare.Of(m).Select(s => s.Member).Distinct().Select(id => new EntityRef(EntityKind.Member, id)), "vigas em volta de lajes com vigotas biapoiadas: verifique de novo as vigas, os pilares e as fundações, refaça as barras e tire a faixa de laje que tiver somado à mão (o cálculo passa a levar às vigas paralelas às vigotas a parte da carga que a capa dá a elas, e tira o mesmo total das vigas de apoio; antes isso era só uma nota)"),
        new(1765, 64, WarpedHeatedShells, "cascas empenadas (quatro nós fora de um plano) com temperatura: calcule e verifique de novo (a carga térmica ficava no plano médio sem o momento do desvio e não se equilibrava: numa placa livre de 2 × 2 m com 0,4 m de desnível e 30 °C, a quina subia 12,7 mm no lugar de 0,12 mm; a retração das etapas construtivas tinha o mesmo erro)"),
        new(1796, 67, m => m.Members.Where(x => Is(x.Material, MaterialKind.Steel) && m.EffectiveDesignOptions(x).ContainsKey(Reacao.Codes.Design.DeflectionKeys.HorizontalRatio)).Select(x => new EntityRef(EntityKind.Member, x.Id)), "vigas de rolamento: verifique de novo (a força transversal da ponte age no topo do trilho e o modelo não tem essa torção; o momento em y ia para a seção inteira, e agora só a mesa superior o leva: a viga da galeria passou de 96 % a 103 % e foi trocada)"),
        new(1796, 67, m => m.Members.Where(x => Is(x.Material, MaterialKind.Timber) && x.Material.Fck is > 0 and var f && Reacao.Codes.Timber.TimberMemberDesigner.ClassOf(x.Material with { Fck = null }) is { } c && f < c.Fc0k - 1).Select(x => new EntityRef(EntityKind.Member, x.Id)), "barras de madeira com f_c0,k no material abaixo do da classe: verifique de novo (a cortante, a flambagem e a flecha usavam f_v0,k, E_0 e G da classe; agora caem com o f_c0,k, NBR 7190-1:2022)"),
    }.Select((f, i) => f with { Level = i + 1, Name = $"{i + 1}" }).Concat(Later()).ToArray();

    // As de arquivo próprio, pela ordem dos PRs.
    private static IEnumerable<Fix> Later() => typeof(SafetyFixes).GetProperties(BindingFlags.NonPublic | BindingFlags.Static)
        .Where(p => p.PropertyType == typeof(Fix)).Select(p => (Fix)p.GetValue(null)! with { Name = p.Name["Correcao".Length..] })
        .OrderBy(f => f.Pr).ThenBy(f => f.Name, StringComparer.Ordinal);
    // Cobertura isolada de uma água: a descrição do caso gerado cita a Tabela 24.
    private static IEnumerable<EntityRef> IsolatedOneSlope(StructuralModel m) => m.LoadCases
        .Where(c => c.Description is { } d && d.Contains("cobertura isolada", StringComparison.Ordinal) && d.Contains("(Tabela 24)", StringComparison.Ordinal))
        .SelectMany(c => c.PanelLoads).Select(l => new EntityRef(EntityKind.Panel, l.Panel)).Distinct();

    // Shed: águas paralelas em planos diferentes, todas caindo para o mesmo lado.
    private static IEnumerable<EntityRef> Sheds(StructuralModel m)
    {
        if (m.Wind is null)
            return [];
        var slopes = m.LoadPanels.Select(p => (p.Id, At: p.Outline[0], N: PlaneGeometry.Normal(p.Outline))).Select(p => p with { N = p.N.Z < 0 ? p.N * -1 : p.N })
            .Where(p => p.N.Z is > 0.1 and < 0.9999).ToList();
        return slopes.Count > 1 && slopes.All(p => Vector3.Dot(p.N, slopes[0].N) > 0.999) && slopes.Any(p => Math.Abs(Vector3.Dot(p.At - slopes[0].At, p.N)) > 0.05)
            ? slopes.Select(p => new EntityRef(EntityKind.Panel, p.Id)) : [];
    }

    // Pano com carga no plano de uma laje e dentro da caixa do contorno dela.
    private static IEnumerable<EntityRef> PanelsInsideSlabs(StructuralModel m)
    {
        var loaded = m.LoadCases.SelectMany(c => c.PanelLoads).Select(l => l.Panel).ToHashSet();
        return m.LoadPanels.Where(p => loaded.Contains(p.Id) && m.Plates.Any(s => s.Outline.Count >= 3 && PlaneGeometry.Normal(s.Outline) is var n
            && p.Outline.All(q => Math.Abs(Vector3.Dot(q - s.Outline[0], n)) < 0.01 && Within(q.X, s.Outline.Select(o => o.X)) && Within(q.Y, s.Outline.Select(o => o.Y)) && Within(q.Z, s.Outline.Select(o => o.Z)))))
            .Select(p => new EntityRef(EntityKind.Panel, p.Id));
        static bool Within(double v, IEnumerable<double> side) => v >= side.Min() - 0.01 && v <= side.Max() + 0.01;
    }

    // Nó apoiado que é parte de uma restrição (corpo rígido, diafragma ou igualdade de graus).
    private static IEnumerable<EntityRef> ConstrainedSupports(StructuralModel m)
    {
        var linked = m.RigidBodies.SelectMany(c => c.Nodes).Concat(m.Diaphragms.SelectMany(c => c.Nodes)).Concat(m.EqualConstraints.SelectMany(c => c.Nodes)).Select(n => n.Id).ToHashSet();
        return m.Supports.Where(s => linked.Contains(s.Node.Id)).Select(s => new EntityRef(EntityKind.Node, s.Node.Id)).Distinct();
    }

    // Cascas com temperatura e o quarto nó fora do plano dos outros três (o elemento empenado).
    private static IEnumerable<EntityRef> WarpedHeatedShells(StructuralModel m) =>
        m.LoadCases.SelectMany(c => c.ShellTemperatures).Select(t => t.Shell).Distinct()
            .Where(s => s.Nodes.Count == 4 && Warp(s) > 1e-6 * Math.Max(1e-9, (V(s.Nodes[0]) - V(s.Nodes[2])).Length))
            .Select(s => new EntityRef(EntityKind.Shell, s.Id));

    private static Vector3 V(Node n) => new(n.X, n.Y, n.Z);

    private static double Warp(ShellElement s)
    {
        var (a, b, c, d) = (V(s.Nodes[0]), V(s.Nodes[1]), V(s.Nodes[2]), V(s.Nodes[3]));
        var normal = Vector3.Cross(c - a, d - b);
        var length = normal.Length;
        return length == 0 ? 0 : Math.Abs(Vector3.Dot(b - a, normal)) / length;
    }

    // Modelos prontos que o #1466 mudou (o pilar sobe no topo; a solda conta só onde encosta).
    private static readonly HashSet<string> Library = ["Tee", "SeatedAngle", "StiffenedSeat", "SeatTee", "MomentFlangePlates", "MomentFlangeTees", "HaunchedKnee", "ApexHaunch", "Gusset", "Brace"];
    private static IEnumerable<EntityRef> LibraryConnections(StructuralModel m) =>
        m.Connections.Where(c => c is DoubleAngleConnection || c is GenericConnection { Template: { } t } && Library.Contains(t)).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct();

    private static IEnumerable<EntityRef> Templated(StructuralModel m, params string[] templates) =>
        m.Connections.Where(c => c is GenericConnection { Template: { } t } && templates.Contains(t)).Select(c => new EntityRef(EntityKind.Node, c.Node)).Distinct();

    // Terça ou viga com o z local para baixo e algum travamento ou telha que diz qual é a mesa de cima.
    private static IEnumerable<EntityRef> UpsideDownSteel(StructuralModel m) => m.Members.Where(x => Is(x.Material, MaterialKind.Steel) && SteelMemberDesigner.UpsideDown(x)
        && (m.EffectiveDesign(x) is { LateralBuckling: not null } or { Role: MemberRole.Purlin }
            || m.EffectiveDesignOptions(x).ContainsKey(ColdFormedKeys.PanelOnTensionFlange))).Select(x => new EntityRef(EntityKind.Member, x.Id));

    private static double Side(Member x, bool larger) => x.Section.Bounds is { } r
        ? larger ? Math.Max(r.YMax - r.YMin, r.ZMax - r.ZMin) : Math.Min(r.YMax - r.YMin, r.ZMax - r.ZMin) : 0;

    // Pilar de concreto com um lado de 5 vezes o outro ou mais (15.9.1), ou com λ acima de 90 em alguma direção.
    private static IEnumerable<EntityRef> WallOrSlenderColumns(StructuralModel m) => m.Members.Where(x => IsConcrete(x.Material)
        && m.EffectiveDesign(x) is { Role: MemberRole.Column } d && Side(x, larger: false) is > 0 and var t
        && (Side(x, larger: true) >= 5 * t - 1e-9
            || new[] { d.BucklingY, d.BucklingZ }.Max(a => a?.Length ?? (a?.Factor ?? 1) * x.Length) * Math.Sqrt(12) / t > 90))
        .Select(x => new EntityRef(EntityKind.Member, x.Id));

    // Viga de concreto com vão menor que duas vezes a altura (22.4.1).
    private static IEnumerable<EntityRef> DeepBeams(StructuralModel m) => m.Members.Where(x => IsConcrete(x.Material)
        && m.EffectiveDesign(x).Role != MemberRole.Column && x.Length < 2 * Side(x, larger: true)).Select(x => new EntityRef(EntityKind.Member, x.Id));

    // Viga de concreto com vão menor que três vezes a altura (22.4.1, limite da contínua).
    private static IEnumerable<EntityRef> ShortBeams(StructuralModel m) => m.Members.Where(x => IsConcrete(x.Material)
        && m.EffectiveDesign(x).Role != MemberRole.Column && x.Length < 3 * Side(x, larger: true)).Select(x => new EntityRef(EntityKind.Member, x.Id));

    // Vigas de concreto que seguem alinhadas por cima de um apoio sem pilar (o vão inteiro muda; sinaliza as que o tocam).
    private static IEnumerable<EntityRef> ContinuousOnSimpleSupports(StructuralModel m)
    {
        var at = m.Members.SelectMany(x => new[] { x.Start.Id, x.End.Id }.Select(n => (Node: n, Member: x))).ToLookup(p => p.Node, p => p.Member);
        return m.Supports.Select(s => at[s.Node.Id].ToList()).Where(g => g.All(x => m.EffectiveDesign(x).Role != MemberRole.Column)).SelectMany(g =>
            g.Where(x => IsConcrete(x.Material) && g.Any(o => o.Id != x.Id && IsConcrete(o.Material)
                && Math.Abs(Vector3.Dot((o.EndPoint - o.StartPoint).Normalized(), (x.EndPoint - x.StartPoint).Normalized())) > 1 - 1e-6)))
            .Select(x => x.Id).Distinct().Select(id => new EntityRef(EntityKind.Member, id));
    }

    // Viga de concreto que segue alinhada noutra depois do nó.
    private static IEnumerable<EntityRef> ContinuousConcreteBeams(StructuralModel m)
    {
        var beams = m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column).ToList();
        var at = beams.SelectMany(x => new[] { x.Start.Id, x.End.Id }.Select(n => (Node: n, Member: x))).ToLookup(p => p.Node, p => p.Member);
        static Vector3 Dir(Member x) => (x.EndPoint - x.StartPoint).Normalized();
        return beams.Where(x => new[] { x.Start.Id, x.End.Id }.Any(n => at[n].Any(o => o.Id != x.Id && Math.Abs(Vector3.Dot(Dir(o), Dir(x))) > 1 - 1e-6)))
            .Select(x => new EntityRef(EntityKind.Member, x.Id));
    }

    // Viga de concreto (não vertical) com pilar de concreto num nó das pontas, e pilar do último lance sob ela.
    private static IEnumerable<EntityRef> BeamsEndingAtColumns(StructuralModel m)
    {
        static bool Vertical(Member x) => Math.Abs(x.Start.X - x.End.X) < 1e-6 && Math.Abs(x.Start.Y - x.End.Y) < 1e-6;
        var columnNodes = m.Members.Where(x => IsConcrete(x.Material) && Vertical(x)).SelectMany(x => new[] { x.Start.Id, x.End.Id }).ToHashSet();
        var beams = m.Members.Where(x => IsConcrete(x.Material) && !Vertical(x) && (columnNodes.Contains(x.Start.Id) || columnNodes.Contains(x.End.Id))).ToList();
        var beamNodes = beams.SelectMany(x => new[] { x.Start.Id, x.End.Id }).ToHashSet();
        // Pilar cujo nó de cima tem viga e nenhum pilar subindo.
        var tops = m.Members.Where(x => IsConcrete(x.Material) && Vertical(x) && (x.End.Z >= x.Start.Z ? x.End : x.Start) is var top && beamNodes.Contains(top.Id)
            && !m.Members.Any(o => o.Id != x.Id && IsConcrete(o.Material) && Vertical(o) && ((o.Start.Id == top.Id && o.End.Z > top.Z) || (o.End.Id == top.Id && o.Start.Z > top.Z))));
        return beams.Concat(tops).Select(x => new EntityRef(EntityKind.Member, x.Id));
    }

    // Pilar de concreto com a ponta de uma viga rotulada num dos nós.
    private static IEnumerable<EntityRef> ColumnsWithPinnedBeams(StructuralModel m)
    {
        var pinned = m.Members.Where(x => m.EffectiveDesign(x).Role != MemberRole.Column)
            .SelectMany(x => new[] { (Node: x.Start.Id, x.ConnectionAtStart.My), (Node: x.End.Id, x.ConnectionAtEnd.My) }).Where(p => p.My == 0).Select(p => p.Node).ToHashSet();
        return m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && (pinned.Contains(x.Start.Id) || pinned.Contains(x.End.Id)))
            .Select(x => new EntityRef(EntityKind.Member, x.Id));
    }

    // Viga de concreto que termina num nó sem pilar por onde outra passa.
    private static IEnumerable<EntityRef> BeamsEndingAtBeams(StructuralModel m)
    {
        static Vector3 Dir(Member x) => (x.EndPoint - x.StartPoint).Normalized();
        var concrete = m.Members.Where(x => IsConcrete(x.Material)).ToList();
        var at = concrete.SelectMany(x => new[] { (Node: x.Start.Id, Member: x), (Node: x.End.Id, Member: x) }).ToLookup(x => x.Node, x => x.Member);
        bool Follows(Member x, IEnumerable<Member> others) => others.Any(o => o.Id != x.Id && Math.Abs(Vector3.Dot(Dir(o), Dir(x))) > 1 - 1e-6);
        return concrete.Where(x => new[] { x.Start.Id, x.End.Id }.Any(n => at[n].All(o => m.EffectiveDesign(o).Role != MemberRole.Column)
            && !Follows(x, at[n]) && at[n].Any(o => o.Id != x.Id && Follows(o, at[n])))).Select(x => new EntityRef(EntityKind.Member, x.Id));
    }

    private static bool Upright(Member x) => Math.Abs(x.Start.X - x.End.X) + Math.Abs(x.Start.Y - x.End.Y) < 0.2 * Math.Abs(x.Start.Z - x.End.Z);

    // Viga de concreto que segue alinhada, em outra barra, por um nó sem apoio nem pilar que desça.
    private static IEnumerable<EntityRef> Continued(StructuralModel m)
    {
        static Vector3 Dir(Member x) => (x.EndPoint - x.StartPoint).Normalized();
        var held = m.Supports.Select(s => s.Node.Id).Concat(m.Members.Where(Upright).Select(x => x.Start.Z > x.End.Z ? x.Start.Id : x.End.Id)).ToHashSet();
        var at = m.Members.Where(x => IsConcrete(x.Material) && !Upright(x)).SelectMany(x => new[] { (Node: x.Start.Id, Member: x), (Node: x.End.Id, Member: x) }).ToLookup(x => x.Node, x => x.Member);
        return at.Where(g => !held.Contains(g.Key)).SelectMany(g => g.Where(x => g.Any(o => o.Id != x.Id && Math.Abs(Vector3.Dot(Dir(o), Dir(x))) > 1 - 1e-6)))
            .Select(x => x.Id).Distinct().Select(id => new EntityRef(EntityKind.Member, id));
    }

    // Viga de concreto com pilar que só sobe num dos nós.
    private static IEnumerable<EntityRef> OnBeams(StructuralModel m)
    {
        var columns = m.Members.Where(Upright).ToList();
        var born = columns.Select(x => x.Start.Z < x.End.Z ? x.Start.Id : x.End.Id).Except(m.Supports.Select(s => s.Node.Id))
            .Except(columns.Select(x => x.Start.Z > x.End.Z ? x.Start.Id : x.End.Id)).ToHashSet();
        return m.Members.Where(x => IsConcrete(x.Material) && !Upright(x) && (born.Contains(x.Start.Id) || born.Contains(x.End.Id))).Select(x => new EntityRef(EntityKind.Member, x.Id));
    }

    // Vigas de concreto que se encontram, desalinhadas, num nó sem pilar nem apoio (sacada com viga de borda, viga sobre viga).
    private static IEnumerable<EntityRef> BeamsMeetingOffColumns(StructuralModel m)
    {
        static Vector3 Dir(Member x) => (x.EndPoint - x.StartPoint).Normalized();
        var supports = m.Supports.Select(s => s.Node.Id).ToHashSet();
        return m.Members.Where(x => IsConcrete(x.Material)).SelectMany(x => new[] { (Node: x.Start.Id, Member: x), (Node: x.End.Id, Member: x) }).GroupBy(p => p.Node, p => p.Member)
            .Where(g => !supports.Contains(g.Key) && g.All(x => m.EffectiveDesign(x).Role != MemberRole.Column) && g.Any(x => Math.Abs(Vector3.Dot(Dir(x), Dir(g.First()))) < 1 - 1e-6))
            .SelectMany(g => g.Select(x => x.Id)).Distinct().Select(id => new EntityRef(EntityKind.Member, id));
    }

    // Vigas com a disposição da seção no cálculo, num modelo com laje: a excentricidade vertical as soldava à laje como viga T.
    private static IEnumerable<EntityRef> PlacedUnderSlabs(StructuralModel m) => m.Plates.All(p => p.Kind == PlateKind.Wall) ? []
        : m.Members.Where(x => x.Placement is { AffectsAnalysis: true, IsNeutral: false } && !Upright(x)).Select(x => new EntityRef(EntityKind.Member, x.Id));

    // Barras com trecho rígido fora da linha dos nós, num modelo com laje: a borda sob o eixo físico não se ligava a elas.
    private static IEnumerable<EntityRef> OffsetBeamsUnderSlabs(StructuralModel m) => m.Plates.Count == 0 ? [] : m.Members.Where(x =>
    {
        var axis = new Vector3(x.End.X - x.Start.X, x.End.Y - x.Start.Y, x.End.Z - x.Start.Z);
        var l = axis.Length;
        return l > 0 && new[] { x.OffsetAtStart, x.OffsetAtEnd }.Any(o => (o - axis * (Vector3.Dot(o, axis) / (l * l))).Length > 1e-3);
    }).Select(x => new EntityRef(EntityKind.Member, x.Id));

    // Pilares circulares de concreto com fundação no pé ou, num modelo com laje, em qualquer nível (punção).
    private static IEnumerable<EntityRef> RoundColumns(StructuralModel m) => m.Members
        .Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column && ConcreteMemberDesigner.CircleOf(x) is not null
            && (m.Plates.Count > 0 || m.Foundations.Any(f => f.Columns.Any(c => c.Node == x.Start.Id || c.Node == x.End.Id))))
        .Select(x => new EntityRef(EntityKind.Member, x.Id));

    // Vigas com TRRF no critério e lajes com TRRF de 90 min ou mais (8.2.1 a 8.2.3 da NBR 15200:2024).
    private static IEnumerable<EntityRef> CheckedForFire(StructuralModel m) => m.Members
        .Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role != MemberRole.Column && ConcreteCriteria.For(m, x).FireMinutes is not null).Select(x => new EntityRef(EntityKind.Member, x.Id))
        .Concat(m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && ConcreteCriteria.ForSlab(m, p).FireMinutes >= 90).Select(p => new EntityRef(EntityKind.Plate, p.Id)));

    // Apoios do primeiro andar acima da base mais funda (StoreyBuilder cortava o primeiro andar só na cota dela).
    private static IEnumerable<EntityRef> BasesAtDifferentLevels(StructuralModel m)
    {
        var (z0, levels) = Reacao.Codes.Stability.StoreyLevels.Of(m);
        return levels.Count == 0 ? [] : m.Supports.Where(s => s.Node.Z > z0 + 1e-3 && s.Node.Z < levels[0] - 1e-3).Select(s => new EntityRef(EntityKind.Node, s.Node.Id));
    }

    // Lajes de concreto com mais pilares por baixo do que os quatro cantos de um vão.
    private static IEnumerable<EntityRef> SlabsOverManySpans(StructuralModel m)
    {
        var tops = m.Members.Where(Upright).Select(x => x.Start.Z > x.End.Z ? x.Start : x.End).Distinct().ToList();
        return m.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material) && tops.Count(n => Math.Abs(n.Z - p.Outline[0].Z) < 0.01
                && n.X > p.Outline.Min(v => v.X) - 0.01 && n.X < p.Outline.Max(v => v.X) + 0.01 && n.Y > p.Outline.Min(v => v.Y) - 0.01 && n.Y < p.Outline.Max(v => v.Y) + 0.01) > 4)
            .Select(p => new EntityRef(EntityKind.Plate, p.Id));
    }

    // Algum lado do contorno fora das duas direções das nervuras: a malha segue os lados.
    private static IEnumerable<EntityRef> RotatedRibs(StructuralModel m) => m.Plates
        .Where(p => p.System is { Type: SlabType.Ribbed, TwoWay: true } || (p.Kind == PlateKind.Slab && p.TwistFactor < 1))
        .Where(p => (p with { LocalAxisX = p.System is { Type: SlabType.Ribbed } rib ? rib.Direction ?? p.LocalAxisX ?? p.Outline[1] - p.Outline[0] : p.LocalAxisX }).DesignAxes() is var (x, y, _)
            && p.Outline.Zip(p.Outline.Skip(1).Append(p.Outline[0]), (a, b) => b - a).Any(e => e.Length > 1e-6
                && Math.Min(Math.Abs(Vector3.Dot(e, x)), Math.Abs(Vector3.Dot(e, y))) > 0.01 * e.Length))
        .Select(p => new EntityRef(EntityKind.Plate, p.Id));

    private static IEnumerable<EntityRef> SolidRegions(StructuralModel m) => m.Plates
        .Where(p => p.System is { Type: SlabType.Ribbed } && p.Regions?.Any(r => r.Kind == SlabRegionKind.Solid) == true).Select(p => new EntityRef(EntityKind.Plate, p.Id));

    // A largura gravada é a média da fôrma, e a menor dela é outra.
    private static IEnumerable<EntityRef> CatalogForms(StructuralModel m) => m.Plates
        .Where(p => p.System is { } s && Reacao.Codes.Concrete.Slabs.SlabTypeDesign.MinimumWidth(s) < s.RibWidth - 1e-6).Select(p => new EntityRef(EntityKind.Plate, p.Id));

    // Vigas no plano da laje tortas em relação às bordas dela ou paralelas a uma borda que não cai no eixo, a até 30 cm.
    private static IEnumerable<EntityRef> BeamsOffTheMesh(StructuralModel m)
    {
        static double Cross(Vector3 a, Vector3 b) => a.X * b.Y - a.Y * b.X;
        var slabs = m.Plates.Where(p => p.Kind == PlateKind.Slab).ToList();
        return m.Members.Where(x => x.Behavior == MemberBehavior.Frame && !Upright(x)).Where(x => slabs.Any(p =>
        {
            var (a, d) = (x.StartPoint, (x.EndPoint - x.StartPoint).Normalized());
            if (Math.Abs(a.Z - p.Outline[0].Z) > 1e-3 || Math.Abs(x.EndPoint.Z - p.Outline[0].Z) > 1e-3
                || Math.Max(a.X, x.EndPoint.X) < p.Outline.Min(v => v.X) - 0.3 || Math.Min(a.X, x.EndPoint.X) > p.Outline.Max(v => v.X) + 0.3
                || Math.Max(a.Y, x.EndPoint.Y) < p.Outline.Min(v => v.Y) - 0.3 || Math.Min(a.Y, x.EndPoint.Y) > p.Outline.Max(v => v.Y) + 0.3)
                return false;
            var sides = p.Outline.Select((v, i) => (A: v, D: (p.Outline[(i + 1) % p.Outline.Count] - v).Normalized())).ToList();
            var parallel = sides.Where(s => Math.Abs(Cross(s.D, d)) < 1e-6).ToList();
            return parallel.Count == 0 && !sides.Any(s => Math.Abs(Vector3.Dot(s.D, d)) < 1e-6)
                || parallel.Any(s => Math.Abs(Cross(s.D, a - s.A)) is > 1e-6 and < 0.3);
        })).Select(x => new EntityRef(EntityKind.Member, x.Id));
    }

    // Pilares de concreto que acabam em cima sem viga em alguma das duas direções dele (a laje que cobre o nó trava as duas).
    private static IEnumerable<EntityRef> FreeTops(StructuralModel m) => m.Members.Where(x => IsConcrete(x.Material) && m.EffectiveDesign(x).Role == MemberRole.Column)
        .Where(x => Reacao.Codes.Concrete.ConcreteMemberDesigner.HasFreeTop(m, x)).Select(x => new EntityRef(EntityKind.Member, x.Id));

    // Pilares de concreto com uma ponta só na viga: sem outro pilar, apoio nem fundação no nó.
    private static IEnumerable<EntityRef> ColumnsHeldByBeams(StructuralModel m)
    {
        var held = m.Supports.Select(s => s.Node.Id).Concat(m.Foundations.SelectMany(f => f.Columns).Select(c => c.Node)).ToHashSet();
        return m.Members.Where(x => IsConcrete(x.Material)).SelectMany(x => new[] { (Node: x.Start.Id, Member: x), (Node: x.End.Id, Member: x) }).GroupBy(p => p.Node, p => p.Member)
            .Where(g => !held.Contains(g.Key)).Select(g => g.ToLookup(x => m.EffectiveDesign(x).Role == MemberRole.Column))
            .Where(g => g[true].Count() == 1 && g[false].Any()).Select(g => g[true].First().Id).Distinct().Select(id => new EntityRef(EntityKind.Member, id));
    }

    // Barras de aço com furos de ligação nas mesas (5.4.2.6).
    private static IEnumerable<EntityRef> HoledFlanges(StructuralModel m)
    {
        var net = new Reacao.Connections.Design.ConnectionNetSections(m);
        return m.Connections.Count == 0 ? [] : m.Members.Where(x => Is(x.Material, MaterialKind.Steel) && net.FlangeHoles(x.Id).Count > 0).Select(x => new EntityRef(EntityKind.Member, x.Id));
    }

    // Barras com comprimento digitado em metros e, com vento, os panos de fechamento.
    private static IEnumerable<EntityRef> Stretched(StructuralModel m) => m.Members.Where(x => TypedLengths(m.EffectiveDesign(x))).Select(x => new EntityRef(EntityKind.Member, x.Id))
        .Concat(m.Wind is null ? [] : m.LoadPanels.Select(p => new EntityRef(EntityKind.Panel, p.Id)));

    private static bool TypedLengths(MemberDesign d) => d.BucklingY?.Length is not null || d.BucklingZ?.Length is not null
        || new[] { d.LateralBuckling?.Top, d.LateralBuckling?.Bottom }.Any(f => f?.UnbracedLength is not null || f?.BracePositions is { Count: > 0 });

    /// <summary>O que refazer, filtrado pelo que o modelo tem. Com o nível gravado (formato 50), as que o projeto não tem;
    /// sem ele, as que entraram num formato posterior ao do arquivo (gravado antes delas com certeza).</summary>
    public static IReadOnlyList<Fix> Missing(int fileFormat, StructuralModel model) =>
        All.Where(f => (model.SavedFixLevel is { } saved ? !f.In(saved) : fileFormat < f.Format) && f.Applies(model)).ToList();

    /// <summary>Sem o nível gravado, as correções do mesmo formato do arquivo: ele pode ter sido gravado antes ou depois
    /// delas (aviso mais brando). Arquivo antigo aberto e salvo no formato 50 continua sem nível: aí todas ficam em dúvida.</summary>
    public static IReadOnlyList<Fix> Uncertain(int fileFormat, StructuralModel model) =>
        model.SavedFixLevel is not null ? []
            : All.Where(f => (fileFormat == f.Format || fileFormat >= LevelFormat) && f.Applies(model)).ToList();
}
