using System.Globalization;
using System.Text;
using Reacao.Core.Model;

namespace Reacao.Core.IO;

/// <summary>Resultado da leitura de um modelo em CSV: o modelo montado (nulo havendo erro) e os erros por linha.</summary>
public sealed record ModelCsvImport(StructuralModel? Model, IReadOnlyList<LoadTableError> Errors)
{
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>
/// Modelo de barras em CSV para planilha, ida e volta (roteiro 6.3): materiais, seções, nós, barras, apoios e cargas,
/// cada tabela depois de uma linha de título que começa com <c>#</c>. Ponto e vírgula e decimal com vírgula, como o
/// Excel em português abre; a tabela de cargas é a do <see cref="LoadTableCsv"/>. Unidades do núcleo (m, kN, kN/m²) e
/// sinais de <c>docs/convencoes.md</c>.
/// <para>Leva o fio e as propriedades que a análise usa: a seção vai pelas propriedades (área, inércias, torção, áreas de
/// cisalhamento) e perde a referência ao catálogo, a não ser que quem lê passe <c>sections</c>. Modificadores de rigidez e
/// trechos rígidos das barras vão. Ficam fora disposição da seção, mísulas, critérios de projeto, aberturas, tipo de laje e regiões das placas,
/// propriedades extras das cascas (espessura de flexão, base elástica, ortotropia), sólidos e cargas pontuais e de borda
/// de casca; o arquivo .reacao guarda tudo. Liberações e molas nas pontas das barras, tirantes/escoras, cascas, placas
/// (contorno, tipo, espessura, malha, fatores de rigidez e de torção, apoio sem continuidade e alinhamento), panos, peso próprio dos casos e combinações vão.</para>
/// </summary>
public static class ModelCsv
{
    private const string Materials = "# Materiais (kN/m², kN/m³, 1/°C, t/m³)";
    private const string Sections = "# Seções (m², m⁴)";
    private const string Nodes = "# Nós (m)";
    private const string Members = "# Barras";
    private const string Supports = "# Apoios (1 = restrito; molas em kN/m e kN·m/rad)";
    private const string Shells = "# Cascas (m)";
    private const string Plates = "# Placas (contorno x y z / x y z ..., m)";
    private const string Panels = "# Panos (contorno x y z / x y z ..., m)";
    private const string Loads = "# Cargas";
    private const string Combinations = "# Combinações (uma linha por caso)";

    private static readonly string[] Titles = [Materials, Sections, Nodes, Members, Supports, Shells, Plates, Panels, Loads, Combinations];

    private static string N(double? v) => LoadTableCsv.N(v);

    private static string Outline(IReadOnlyList<Vector3> points) => string.Join(" / ", points.Select(p => $"{N(p.X)} {N(p.Y)} {N(p.Z)}"));

    private static List<Vector3> OutlineOf(string text)
    {
        var points = new List<Vector3>();
        foreach (var point in text.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var xyz = point.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (xyz.Length != 3)
                throw new FormatException($"Ponto \"{point}\" do contorno precisa de x y z separados por espaço.");
            points.Add(new Vector3(LoadTableCsv.ParseNumber(xyz[0], "contorno", ';'), LoadTableCsv.ParseNumber(xyz[1], "contorno", ';'),
                LoadTableCsv.ParseNumber(xyz[2], "contorno", ';')));
        }

        return points;
    }

    /// <summary>Nome de cada item na tabela: dois diferentes com o mesmo nome (perfil do catálogo e um editado à mão) não se misturam na volta.</summary>
    private static Dictionary<TItem, string> Names<TItem>(IEnumerable<TItem> items, Func<TItem, string> name) where TItem : notnull
    {
        var (names, used) = (new Dictionary<TItem, string>(), new HashSet<string>(StringComparer.Ordinal));
        foreach (var x in items.Distinct())
        {
            var (free, k) = (name(x), 2);
            while (!used.Add(free))
                free = $"{name(x)} ({k++})";
            names[x] = free;
        }

        return names;
    }

    private static T Valid<T>(T item, IReadOnlyList<string> errors) => errors.Count == 0 ? item : throw new FormatException(errors[0]);

    private static string T(string t) => LoadTableCsv.Text(t);

    // Ligação da ponta: vazio = rígida; senão Fx/Fy/Fz/Mx/My/Mz com r = rígido e número = mola (0 = liberado).
    private static string Ends(EndConnection e) =>
        e == EndConnection.Rigid ? "" : string.Join('/', e.Stiffnesses.Select(k => double.IsPositiveInfinity(k) ? "r" : N(k)));

    private static EndConnection EndsOf(string text)
    {
        if (text.Length == 0)
            return EndConnection.Rigid;
        var parts = text.Split('/');
        if (parts.Length != 6)
            throw new FormatException($"Ligação \"{text}\" precisa de seis valores separados por / (r = rígido, 0 = liberado).");
        var k = parts.Select(p => p.Trim() is "r" or "R" ? EndConnection.RigidStiffness : LoadTableCsv.ParseNumber(p.Trim(), "ligacao", ';')).ToArray();
        if (k.Any(x => x < 0))
            throw new FormatException($"Ligação \"{text}\" com rigidez negativa.");
        return new EndConnection(k[0], k[1], k[2], k[3], k[4], k[5]);
    }

    // Modificadores de rigidez: vazio = nenhum; senão axial/flexão y/flexão z/torção/cortante y/cortante z.
    private static string Modifiers(StiffnessModifiers? k) => k is null ? "" : string.Join('/', k.Values.Select(v => N(v)));

    private static StiffnessModifiers? ModifiersOf(string text)
    {
        if (text.Length == 0)
            return null;
        var k = text.Split('/').Select(p => LoadTableCsv.ParseNumber(p.Trim(), "modificadores", ';')).ToArray();
        if (k.Length != 6)
            throw new FormatException($"Modificadores \"{text}\" precisam de seis valores separados por / (axial, flexão y, flexão z, torção, cortante y, cortante z).");
        if (k.Any(v => !(v > 0) || !double.IsFinite(v)))
            throw new FormatException($"Modificadores \"{text}\": cada fator precisa ser positivo.");
        return new StiffnessModifiers(k[0], k[1], k[2], k[3], k[4], k[5]);
    }

    // Trecho rígido da ponta, do nó ao início da parte deformável, em eixos globais (m): vazio = nenhum; senão "x y z".
    private static string Offset(Vector3 v) => v.IsZero ? "" : $"{N(v.X)} {N(v.Y)} {N(v.Z)}";

    private static Vector3 OffsetOf(string text, string column)
    {
        if (text.Length == 0)
            return Vector3.Zero;
        var xyz = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (xyz.Length != 3)
            throw new FormatException($"Trecho rígido \"{text}\" precisa de x y z separados por espaço.");
        return new Vector3(LoadTableCsv.ParseNumber(xyz[0], column, ';'), LoadTableCsv.ParseNumber(xyz[1], column, ';'), LoadTableCsv.ParseNumber(xyz[2], column, ';'));
    }

    private static string Limit(AxialLimit l) => l switch
    {
        AxialLimit.TensionOnly => "tracao",
        AxialLimit.CompressionOnly => "compressao",
        _ => "",
    };

    public static string Write(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var sb = new StringBuilder();
        sb.Append(Materials).Append("\nmaterial;e;g;peso;dilatacao;densidade;tipo;fy;fu;fck;classe\n");
        var materials = Names(model.Members.Select(b => b.Material).Concat(model.Shells.Select(s => s.Material)).Concat(model.Plates.Select(p => p.Material)), m => m.Name);
        var sections = Names(model.Members.Select(b => b.Section), x => x.Name);
        foreach (var (m, name) in materials)
            sb.Append($"{T(name)};{N(m.ElasticModulus)};{N(m.ShearModulus)};{N(m.UnitWeight)};{N(m.ThermalExpansion)};{N(m.MassDensity)};{(m.Kind == default ? "" : m.Kind.ToString())};{N(m.Fy)};{N(m.Fu)};{N(m.Fck)};{(m.Grade is null ? "" : T(m.Grade))}\n");
        sb.Append(Sections).Append("\nsecao;area;iy;iz;j;ay;az\n");
        foreach (var (s, name) in sections)
            sb.Append($"{T(name)};{N(s.Area)};{N(s.InertiaY)};{N(s.InertiaZ)};{N(s.TorsionConstant)};{N(s.ShearAreaY)};{N(s.ShearAreaZ)}\n");
        sb.Append(Nodes).Append("\nno;x;y;z\n");
        foreach (var n in model.Nodes)
            sb.Append($"{n.Id};{N(n.X)};{N(n.Y)};{N(n.Z)}\n");
        sb.Append(Members).Append("\nbarra;no_inicial;no_final;secao;material;tipo;rotacao;limite;ligacao_inicio;ligacao_fim;modificadores;trecho_inicio;trecho_fim\n");
        foreach (var b in model.Members)
            sb.Append($"{b.Id};{b.Start.Id};{b.End.Id};{T(sections[b.Section])};{T(materials[b.Material])};{(b.Behavior == MemberBehavior.Truss ? "trelica" : "portico")};{N(b.RollAngle)};{Limit(b.AxialLimit)};{Ends(b.ConnectionAtStart)};{Ends(b.ConnectionAtEnd)};{Modifiers(b.Modifiers)};{Offset(b.OffsetAtStart)};{Offset(b.OffsetAtEnd)}\n");
        sb.Append(Supports).Append("\nno;ux;uy;uz;rx;ry;rz;kux;kuy;kuz;krx;kry;krz\n");
        foreach (var s in model.Supports)
            sb.Append(s.Node.Id).Append(';').Append(string.Join(';', s.Fixes.Select(f => f ? "1" : "0")))
                .Append(';').Append(string.Join(';', s.Springs.Select(k => N(k)))).Append('\n');
        if (model.Shells.Count > 0)
        {
            sb.Append(Shells).Append("\ncasca;no1;no2;no3;no4;espessura;material\n");
            foreach (var s in model.Shells)
                sb.Append($"{s.Id};{string.Join(';', s.Nodes.Select(n => n.Id.ToString(CultureInfo.InvariantCulture)))}{(s.IsTriangle ? ";" : "")};{N(s.Thickness)};{T(materials[s.Material])}\n");
        }

        if (model.Plates.Count > 0)
        {
            sb.Append(Plates).Append("\nplaca;tipo;espessura;material;malha;fator_rigidez;contorno;fator_torcao;apoiada;alinhamento;reacao_solo;tensao_solo\n");
            foreach (var p in model.Plates)
                sb.Append($"{p.Id};{(p.Kind == PlateKind.Wall ? "parede" : "laje")};{N(p.Thickness)};{T(materials[p.Material])};{N(p.MeshSize)};{N(p.StiffnessFactor)};{Outline(p.Outline)};{(p.TwistFactor == 1 ? "" : N(p.TwistFactor))};{(p.Hinged ? "sim" : "")};{p.Alignment switch { PlateAlignment.Top => "topo", PlateAlignment.Bottom => "base", _ => "" }};{(p.FoundationModulus is { } ks ? N(ks) : "")};{(p.SoilPressure is { } sp ? N(sp) : "")}\n");
        }

        if (model.LoadPanels.Count > 0)
        {
            sb.Append(Panels).Append("\npano;distribuicao;vao_x;vao_y;vao_z;contorno;barras\n");
            foreach (var p in model.LoadPanels)
                sb.Append($"{p.Id};{(p.Distribution == PanelDistribution.OneWay ? "uma" : "duas")};{N(p.SpanDirection?.X)};{N(p.SpanDirection?.Y)};{N(p.SpanDirection?.Z)};{Outline(p.Outline)};{string.Join(' ', p.Members ?? [])}\n");
        }

        sb.Append(Loads).Append('\n').Append(LoadTableCsv.Export(model.LoadCases, out var skipped));
        if (skipped > 0)
            sb.Append($"# {skipped} carga(s) pontual ou de borda de casca ou de sólido ficaram fora: a tabela não as tem.\n");
        if (model.Combinations.Count > 0)
        {
            sb.Append(Combinations).Append("\ncombinacao;tipo;caso;fator;descricao\n");
            foreach (var c in model.Combinations)
                for (var i = 0; i < c.Terms.Count; i++)
                    sb.Append($"{T(c.Name)};{(c.Kind == CombinationKind.User ? "" : c.Kind.ToString())};{T(c.Terms[i].Case.Name)};{N(c.Terms[i].Factor)};{(i == 0 && c.Description is { } d ? T(d) : "")}\n");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Monta um modelo novo a partir do CSV de <see cref="Write"/>. Tudo ou nada: havendo erro em qualquer linha, o modelo
    /// é nulo. <paramref name="sections"/> e <paramref name="materials"/> podem trocar uma seção ou um material pelo nome
    /// (o catálogo, por exemplo); sem eles, ou quando devolvem nulo, valem as propriedades das tabelas.
    /// </summary>
    public static ModelCsvImport Read(string csv, Func<string, Section?>? sections = null, Func<string, Material?>? materials = null)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var errors = new List<LoadTableError>();
        var lines = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = new Dictionary<string, int>();
        for (var i = 0; i < lines.Length; i++)
            if (Titles.FirstOrDefault(t => lines[i].TrimStart('﻿').StartsWith(t, StringComparison.Ordinal)) is { } title)
                blocks[title] = i;
        foreach (var t in new[] { Nodes, Members })
            if (!blocks.ContainsKey(t))
                errors.Add(new(1, $"Falta a tabela \"{t}\"."));
        if (errors.Count > 0)
            return new(null, errors);

        // Linhas de dados de uma tabela: do cabeçalho até o próximo título.
        IEnumerable<(int Line, List<string> Cells)> Rows(string title)
        {
            if (!blocks.TryGetValue(title, out var start))
                yield break;
            var header = true;
            for (var i = start + 1; i < lines.Length && !Titles.Any(t => lines[i].StartsWith(t, StringComparison.Ordinal)); i++)
            {
                if (lines[i].Trim().Length == 0 || lines[i].TrimStart().StartsWith('#'))
                    continue;
                if (header)
                {
                    header = false;
                    continue;
                }

                yield return (i + 1, LoadTableCsv.Split(lines[i], ';'));
            }
        }

        static string Cell(List<string> c, int i) => i < c.Count ? c[i].Trim() : "";
        static double Num(List<string> c, int i, string column) => Cell(c, i).Length == 0 ? 0 : LoadTableCsv.ParseNumber(Cell(c, i), column, ';');
        static int Int(List<string> c, int i, string column) => LoadTableCsv.ParseInt(Cell(c, i), column);

        void Each(string title, Action<List<string>> read)
        {
            foreach (var (line, cells) in Rows(title))
            {
                try
                {
                    read(cells);
                }
                catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
                {
                    errors.Add(new(line, e.Message));
                }
            }
        }

        var mats = new Dictionary<string, Material>(StringComparer.Ordinal);
        Each(Materials, c =>
        {
            var name = Cell(c, 0);
            // tipo, fy e fu (kN/m²) são opcionais: sem eles (CSV antigo) o aço não seria reconhecido pela verificação.
            var kind = Cell(c, 6).Length == 0 ? default
                : Enum.TryParse<MaterialKind>(Cell(c, 6), true, out var k) ? k : throw new FormatException($"Tipo de material \"{Cell(c, 6)}\" desconhecido.");
            mats[name] = materials?.Invoke(name) ?? new Material(name, Num(c, 1, "e"), Num(c, 3, "peso"), Num(c, 2, "g"), Num(c, 4, "dilatacao"),
                Num(c, 5, "densidade"))
            {
                Kind = kind,
                Fy = Cell(c, 7).Length == 0 ? null : Num(c, 7, "fy"),
                Fu = Cell(c, 8).Length == 0 ? null : Num(c, 8, "fu"),
                Fck = Cell(c, 9).Length == 0 ? null : Num(c, 9, "fck"),
                Grade = Cell(c, 10).Length == 0 ? null : Cell(c, 10),
            };
        });
        var secs = new Dictionary<string, Section>(StringComparer.Ordinal);
        Each(Sections, c =>
        {
            var name = Cell(c, 0);
            secs[name] = sections?.Invoke(name) ?? new Section(name, Num(c, 1, "area"), Num(c, 2, "iy"), Num(c, 3, "iz"), Num(c, 4, "j"),
                Num(c, 5, "ay"), Num(c, 6, "az"));
        });

        var model = new StructuralModel();
        Each(Nodes, c => model.AddNode(Int(c, 0, "no"), Num(c, 1, "x"), Num(c, 2, "y"), Num(c, 3, "z")));
        Node NodeOf(int id) => model.FindNode(id) ?? throw new FormatException($"O nó {id} não existe na tabela de nós.");
        Each(Members, c =>
        {
            var section = Cell(c, 3);
            var material = Cell(c, 4);
            var s = secs.GetValueOrDefault(section) ?? sections?.Invoke(section) ?? throw new FormatException($"A seção \"{section}\" não está na tabela de seções.");
            var m = mats.GetValueOrDefault(material) ?? materials?.Invoke(material) ?? throw new FormatException($"O material \"{material}\" não está na tabela de materiais.");
            var behavior = LoadTableCsv.Normalize(Cell(c, 5)) switch
            {
                "" or "portico" => MemberBehavior.Frame,
                "trelica" => MemberBehavior.Truss,
                _ => throw new FormatException($"Tipo de barra \"{Cell(c, 5)}\" desconhecido (use portico ou trelica)."),
            };
            model.AddMember(new Member(Int(c, 0, "barra"), NodeOf(Int(c, 1, "no_inicial")), NodeOf(Int(c, 2, "no_final")), s, m, behavior)
            {
                RollAngle = Num(c, 6, "rotacao"),
                AxialLimit = LoadTableCsv.Normalize(Cell(c, 7)) switch
                {
                    "" => AxialLimit.None,
                    "tracao" => AxialLimit.TensionOnly,
                    "compressao" => AxialLimit.CompressionOnly,
                    _ => throw new FormatException($"Limite \"{Cell(c, 7)}\" desconhecido (use tracao, compressao ou deixe vazio)."),
                },
                ConnectionAtStart = EndsOf(Cell(c, 8)),
                ConnectionAtEnd = EndsOf(Cell(c, 9)),
                Modifiers = ModifiersOf(Cell(c, 10)),
                OffsetAtStart = OffsetOf(Cell(c, 11), "trecho_inicio"),
                OffsetAtEnd = OffsetOf(Cell(c, 12), "trecho_fim"),
            });
        });
        Each(Supports, c =>
        {
            var fixes = Enumerable.Range(1, 6).Select(i => Cell(c, i) switch
            {
                "1" => true,
                "0" or "" => false,
                var x => throw new FormatException($"\"{x}\" não é 0 nem 1 na restrição do apoio."),
            }).ToArray();
            model.AddSupport(new Support(NodeOf(Int(c, 0, "no")), fixes, Enumerable.Range(7, 6).Select(i => Num(c, i, "mola")).ToArray()));
        });

        Material MaterialOf(string name) =>
            mats.GetValueOrDefault(name) ?? materials?.Invoke(name) ?? throw new FormatException($"O material \"{name}\" não está na tabela de materiais.");
        Each(Shells, c =>
        {
            var n = Enumerable.Range(1, 4).Select(i => Cell(c, i)).Where(x => x.Length > 0).Select(x => NodeOf(LoadTableCsv.ParseInt(x, "no"))).ToArray();
            var (id, t, m) = (Int(c, 0, "casca"), Num(c, 5, "espessura"), MaterialOf(Cell(c, 6)));
            model.AddShell(n.Length switch
            {
                3 => new ShellElement(id, n[0], n[1], n[2], t, m),
                4 => new ShellElement(id, n[0], n[1], n[2], n[3], t, m),
                _ => throw new FormatException("A casca precisa de 3 ou 4 nós."),
            });
        });
        Each(Plates, c =>
        {
            var plate = new Plate(Int(c, 0, "placa"), OutlineOf(Cell(c, 6)), Num(c, 2, "espessura"), MaterialOf(Cell(c, 3)), Num(c, 4, "malha"))
            {
                Kind = LoadTableCsv.Normalize(Cell(c, 1)) switch
                {
                    "" or "laje" => PlateKind.Slab,
                    "parede" => PlateKind.Wall,
                    _ => throw new FormatException($"Tipo de placa \"{Cell(c, 1)}\" desconhecido (use laje ou parede)."),
                },
                StiffnessFactor = Cell(c, 5).Length == 0 ? 1 : Num(c, 5, "fator_rigidez"),
                // Colunas do fim (01/01/2027): CSV antigo sem elas lê a laje contínua, torção cheia e no meio.
                FoundationModulus = Cell(c, 10).Length == 0 ? null : Num(c, 10, "reacao_solo"),
                SoilPressure = Cell(c, 11).Length == 0 ? null : Num(c, 11, "tensao_solo"),
                TwistFactor = Cell(c, 7).Length == 0 ? 1 : Num(c, 7, "fator_torcao"),
                Hinged = LoadTableCsv.Normalize(Cell(c, 8)) switch
                {
                    "" or "nao" => false,
                    "sim" => true,
                    _ => throw new FormatException($"Apoiada \"{Cell(c, 8)}\" desconhecido (use sim ou deixe vazio)."),
                },
                Alignment = LoadTableCsv.Normalize(Cell(c, 9)) switch
                {
                    "" or "meio" => PlateAlignment.Middle,
                    "topo" => PlateAlignment.Top,
                    "base" => PlateAlignment.Bottom,
                    _ => throw new FormatException($"Alinhamento \"{Cell(c, 9)}\" desconhecido (use topo, meio ou base)."),
                },
            };
            model.SetPlate(Valid(plate, plate.Validate()));
        });
        Each(Panels, c =>
        {
            var oneWay = LoadTableCsv.Normalize(Cell(c, 1)) switch
            {
                "" or "duas" => false,
                "uma" => true,
                _ => throw new FormatException($"Distribuição \"{Cell(c, 1)}\" desconhecida (use uma ou duas direções)."),
            };
            var panel = new LoadPanel(Int(c, 0, "pano"), OutlineOf(Cell(c, 5)), oneWay ? PanelDistribution.OneWay : PanelDistribution.TwoWay)
            {
                SpanDirection = Cell(c, 2).Length + Cell(c, 3).Length + Cell(c, 4).Length == 0 ? null
                    : new Vector3(Num(c, 2, "vao_x"), Num(c, 3, "vao_y"), Num(c, 4, "vao_z")),
                Members = Cell(c, 6).Length == 0 ? null
                    : [.. Cell(c, 6).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => LoadTableCsv.ParseInt(x, "barras"))],
            };
            model.SetLoadPanel(Valid(panel, panel.Validate()));
        });

        if (errors.Count == 0 && blocks.TryGetValue(Loads, out var loadsAt))
        {
            var next = Titles.Select(t => blocks.GetValueOrDefault(t, -1)).Where(i => i > loadsAt).DefaultIfEmpty(lines.Length).Min();
            // A tabela de cargas fica entre linhas em branco do resto, com os números de linha do arquivo inteiro.
            var table = string.Join('\n', lines.Select((l, i) => i > loadsAt && i < next ? l : ""));
            errors.AddRange(LoadTableCsv.Import(model, table).Errors);
        }

        if (errors.Count == 0)
        {
            var cases = model.LoadCases.GroupBy(c => c.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var combos = new List<(string Name, CombinationKind Kind, string? Description, List<(LoadCase, double)> Terms)>();
            Each(Combinations, c =>
            {
                var name = Cell(c, 0);
                if (name.Length == 0)
                    throw new FormatException("Falta o nome da combinação.");
                var kind = Cell(c, 1).Length == 0 ? CombinationKind.User
                    : Enum.TryParse<CombinationKind>(Cell(c, 1), true, out var k) && Enum.IsDefined(k) ? k
                    : throw new FormatException($"Tipo de combinação \"{Cell(c, 1)}\" desconhecido.");
                var lc = cases.GetValueOrDefault(Cell(c, 2)) ?? throw new FormatException($"O caso \"{Cell(c, 2)}\" não está na tabela de cargas.");
                var term = (lc, LoadTableCsv.ParseNumber(Cell(c, 3), "fator", ';'));
                var description = Cell(c, 4).Length == 0 ? null : Cell(c, 4);
                if (combos.Count > 0 && combos[^1].Name == name)
                    combos[^1].Terms.Add(term);
                else
                    combos.Add((name, kind, description, [term]));
            });
            foreach (var (name, kind, description, terms) in combos)
                model.AddCombination(new LoadCombination(name, terms) { Kind = kind, Description = description });
        }

        return errors.Count == 0 ? new(model, errors) : new(null, errors);
    }
}
