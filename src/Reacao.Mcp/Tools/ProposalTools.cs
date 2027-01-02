using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Reacao.Editor.Assistant;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Propostas ao modelo aberto no aplicativo (ADR 0091). Nenhuma ferramenta daqui altera o modelo: propor só põe a
/// proposta na caixa do App, e quem aplica é o usuário, aprovando na tela.
/// </summary>
[McpServerToolType]
public sealed class ProposalTools
{
    /// <summary>Leitura dos argumentos: o "tipo" da operação pode vir fora de ordem, porque clientes MCP reordenam as chaves do JSON.</summary>
    public static System.Text.Json.JsonSerializerOptions JsonOptions { get; } = new(McpJsonUtilities.DefaultOptions)
    {
        AllowOutOfOrderMetadataProperties = true,
        // aproveitamento infinito (resistência nula, como o painel de alma com N acima de N_y) sai "Infinity", não erro
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        TypeInfoResolver = System.Text.Json.Serialization.Metadata.JsonTypeInfoResolver.WithAddedModifier(McpJsonUtilities.DefaultOptions.TypeInfoResolver!, EngineerShapes),
    };

    /// <summary>
    /// Formas que o cliente transcreve do jeito do engenheiro e que só têm uma leitura: um número só onde a operação
    /// espera lista ("cpi": 0.2 é [0.2]) e o nome do polígono no número de lados da torre ("quadrada" é 4). Só no campo da
    /// operação: as listas de dentro (pontos de um contorno) continuam exigindo a forma inteira.
    /// </summary>
    private static void EngineerShapes(System.Text.Json.Serialization.Metadata.JsonTypeInfo info)
    {
        if (!typeof(ProposalOperation).IsAssignableFrom(info.Type))
            return;
        foreach (var p in info.Properties)
        {
            if (p.PropertyType == typeof(IReadOnlyList<int>) && p.Name == "barras")
                p.CustomConverter = new Bars();
            else if (p.PropertyType == typeof(IReadOnlyList<double>))
                p.CustomConverter = new SingleOrList<double>();
            else if (p.PropertyType == typeof(IReadOnlyList<int>))
                p.CustomConverter = new SingleOrList<int>();
            else if (p.PropertyType == typeof(bool))
                p.CustomConverter = new YesNo();
            else if (p.PropertyType == typeof(int) && p.Name == "lados")
                p.CustomConverter = new PolygonSides();
        }
    }

    private sealed class SingleOrList<T> : System.Text.Json.Serialization.JsonConverter<IReadOnlyList<T>>
    {
        public override IReadOnlyList<T>? Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options) =>
            reader.TokenType == System.Text.Json.JsonTokenType.Number
                ? [System.Text.Json.JsonSerializer.Deserialize<T>(ref reader, options)!]
                : System.Text.Json.JsonSerializer.Deserialize<List<T>>(ref reader, options);

        public override void Write(System.Text.Json.Utf8JsonWriter writer, IReadOnlyList<T> value, System.Text.Json.JsonSerializerOptions options) =>
            System.Text.Json.JsonSerializer.Serialize(writer, value.ToList(), options);
    }

    /// <summary>
    /// "barras": os números, um número só, uma palavra ("vigas", "todas") ou um filtro {funcao, secao, cota, eixoX, eixoY,
    /// aproveitamentoMin}. Palavra e filtro viram <see cref="MemberSelection"/>, trocada pelos números na proposta.
    /// </summary>
    private sealed class Bars : System.Text.Json.Serialization.JsonConverter<IReadOnlyList<int>>
    {
        private static readonly System.Text.Json.JsonSerializerOptions Filter = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

        public override IReadOnlyList<int>? Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options)
        {
            try
            {
                return reader.TokenType switch
                {
                    System.Text.Json.JsonTokenType.Number => [reader.GetInt32()],
                    System.Text.Json.JsonTokenType.String => new MemberSelection(MemberFilter.FromWord(reader.GetString() ?? "")),
                    System.Text.Json.JsonTokenType.StartObject => new MemberSelection(System.Text.Json.JsonSerializer.Deserialize<MemberFilter>(ref reader, Filter)!),
                    _ => System.Text.Json.JsonSerializer.Deserialize<List<int>>(ref reader, options),
                };
            }
            catch (ProposalException e)
            {
                throw new System.Text.Json.JsonException("Valor " + e.Message["Barras ".Length..]);
            }
        }

        public override void Write(System.Text.Json.Utf8JsonWriter writer, IReadOnlyList<int> value, System.Text.Json.JsonSerializerOptions options) =>
            System.Text.Json.JsonSerializer.Serialize(writer, value.ToList(), options);
    }

    /// <summary>Sim ou não como o engenheiro escreve: "sim"/"não" valem true/false; o resto pede true ou false.</summary>
    private sealed class YesNo : System.Text.Json.Serialization.JsonConverter<bool>
    {
        public override bool Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options) => reader.TokenType switch
        {
            System.Text.Json.JsonTokenType.True => true,
            System.Text.Json.JsonTokenType.False => false,
            System.Text.Json.JsonTokenType.String => Reacao.Editor.Assistant.ProposalNames.Plain(reader.GetString() ?? "") switch
            {
                "sim" or "s" or "true" or "verdadeiro" => true,
                "nao" or "n" or "false" or "falso" => false,
                _ => throw new System.Text.Json.JsonException($"Valor \"{reader.GetString()}\" não é sim ou não: escreva true ou false; se não for claro, pergunte ao usuário."),
            },
            _ => throw new System.Text.Json.JsonException("Este campo é sim ou não: escreva true ou false."),
        };

        public override void Write(System.Text.Json.Utf8JsonWriter writer, bool value, System.Text.Json.JsonSerializerOptions options) => writer.WriteBooleanValue(value);
    }

    private sealed class PolygonSides : System.Text.Json.Serialization.JsonConverter<int>
    {
        public override int Read(ref System.Text.Json.Utf8JsonReader reader, Type type, System.Text.Json.JsonSerializerOptions options)
        {
            if (reader.TokenType != System.Text.Json.JsonTokenType.String)
                return reader.GetInt32();
            var word = Reacao.Editor.Assistant.ProposalNames.Plain(reader.GetString() ?? "");
            return word switch
            {
                "triangular" or "triangulo" => 3,
                "quadrada" or "quadrado" or "quadrangular" => 4,
                _ when int.TryParse(word, out var n) => n,
                _ => throw new System.Text.Json.JsonException($"Valor \"{reader.GetString()}\" não é número de lados ('triangular' = 3, 'quadrada' = 4); se não for claro, pergunte ao usuário."),
            };
        }

        public override void Write(System.Text.Json.Utf8JsonWriter writer, int value, System.Text.Json.JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }

    /// <summary>Como <see cref="JsonOptions"/>, mas campo que a operação não tem é erro.</summary>
    public static System.Text.Json.JsonSerializerOptions Strict { get; } = new(JsonOptions)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    /// <summary>
    /// Confere as operações antes do servidor ler os argumentos. Sem isto, operação ou campo que não existe voltava ao
    /// cliente só como "An error occurred invoking", e o assistente tentava de outro jeito em vez de dizer ao usuário
    /// que o Reação não faz aquilo. Campo a mais também é recusado: lido em silêncio, ele sumia sem aviso.
    /// </summary>
    /// <summary>Resposta ao pedido que o cliente cancelou no meio: o cálculo parou e o modelo não mudou.</summary>
    public static ModelContextProtocol.Protocol.CallToolResult Cancelled() => new()
    {
        IsError = true,
        Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = "Cancelado: o cálculo parou no meio e nada mudou no modelo. Diga isso ao usuário e espere o próximo pedido." }],
    };

    public static ModelContextProtocol.Protocol.CallToolResult? CheckOperations(ModelContextProtocol.Protocol.CallToolRequestParams? request) =>
        request?.Name is ("reacao_propor" or "reacao_analisar_proposta") && request.Arguments?.TryGetValue("operacoes", out var ops) == true
            && Problem(ops) is { } text
            ? new ModelContextProtocol.Protocol.CallToolResult { IsError = true, Content = [new ModelContextProtocol.Protocol.TextContentBlock { Text = text }] }
            : null;

    /// <summary>O que impede ler as operações, como o cliente recebe; nulo se estão certas.</summary>
    public static string? Problem(System.Text.Json.JsonElement operations)
    {
        try
        {
            System.Text.Json.JsonSerializer.Deserialize<ProposalOperation[]>(operations, Strict);
            return null;
        }
        catch (System.Text.Json.JsonException e) when (OnlyOptionalMissing(e))
        {
            return null;
        }
        catch (System.Text.Json.JsonException e)
        {
            return Refusal(e, operations);
        }
        catch (NotSupportedException)
        {
            // Sem "tipo", a leitura tenta criar a classe abstrata e falha com NotSupportedException.
            return "Toda operação precisa do campo \"tipo\", o primeiro de cada uma." + Proposal.Unchanged(null);
        }
    }

    /// <summary>Lê as operações como o servidor: conferidas como em <see cref="CheckOperations"/>, depois lidas.</summary>
    public static ProposalOperation[] Read(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return Problem(doc.RootElement) is { } text
            ? throw new System.Text.Json.JsonException(text)
            : System.Text.Json.JsonSerializer.Deserialize<ProposalOperation[]>(doc.RootElement, JsonOptions)!;
    }

    private static readonly System.Text.RegularExpressions.Regex MissingRequired = new("for type '([^']*)' was missing required properties including: (.*)\\.");

    /// <summary>Campo que falta mas aceita nulo (seção da composta, horizontal da torre) não é falta: a operação decide.</summary>
    private static bool OnlyOptionalMissing(System.Text.Json.JsonException e)
    {
        var m = MissingRequired.Match(e.Message);
        if (!m.Success || typeof(ProposalOperation).Assembly.GetType(m.Groups[1].Value) is not { } type)
            return false;
        var missing = System.Text.RegularExpressions.Regex.Matches(m.Groups[2].Value, "'([^']*)'").Select(x => x.Groups[1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var context = new System.Reflection.NullabilityInfoContext();
        var parameters = type.GetConstructors().MaxBy(c => c.GetParameters().Length)!.GetParameters().Where(p => missing.Contains(p.Name!)).ToList();
        return parameters.Count == missing.Count && parameters.All(p => context.Create(p).WriteState == System.Reflection.NullabilityState.Nullable);
    }

    private static readonly IReadOnlyDictionary<string, Type> Operations = typeof(ProposalOperation)
        .GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonDerivedTypeAttribute), false)
        .Cast<System.Text.Json.Serialization.JsonDerivedTypeAttribute>().ToDictionary(a => (string)a.TypeDiscriminator!, a => a.DerivedType);

    /// <summary>A recusa da leitura, terminada como as do Editor: nada mudou e a tela da operação (pelo "tipo" dela).</summary>
    internal static string Refusal(System.Text.Json.JsonException e, System.Text.Json.JsonElement? operations = null)
    {
        var text = RefusalText(e, operations);
        string? tipo = null;
        var unknown = System.Text.RegularExpressions.Regex.Match(e.Message, "type discriminator id '([^']*)'");
        if (unknown.Success)
            tipo = Nearest(unknown.Groups[1].Value, Operations.Keys);
        else if (operations is { ValueKind: System.Text.Json.JsonValueKind.Array } ops && System.Text.RegularExpressions.Regex.Match(e.Path ?? "", @"^\$\[(\d+)\]") is { Success: true } at
                 && int.Parse(at.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) is var k && k < ops.GetArrayLength()
                 && ops[k].ValueKind == System.Text.Json.JsonValueKind.Object && ops[k].TryGetProperty("tipo", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String)
            tipo = t.GetString();
        return text + Proposal.Unchanged(tipo);
    }

    private static string RefusalText(System.Text.Json.JsonException e, System.Text.Json.JsonElement? operations)
    {
        const string Tell = " Diga ao usuário que o Reação ainda não faz isso por proposta; não monte uma aproximação com outras operações sem ele pedir.";
        var at = e.Path is { } path ? $" (em {path})" : "";
        var unknown = System.Text.RegularExpressions.Regex.Match(e.Message, "type discriminator id '([^']*)'");
        if (unknown.Success)
        {
            var name = unknown.Groups[1].Value;
            return Nearest(name, Operations.Keys) is { } guess
                ? $"Operação \"{name}\" não existe{at}. Você quis dizer \"{guess}\"? Corrija e proponha de novo."
                : $"Operação \"{name}\" não existe{at}. As que existem: {string.Join(", ", Operations.Keys.Order())}." + Tell;
        }

        var field = System.Text.RegularExpressions.Regex.Match(e.Message, "JSON property '([^']*)' could not be mapped");
        if (field.Success)
        {
            var name = field.Groups[1].Value;
            var fields = OperationAt(operations, e.Path) is { } type
                ? type.GetConstructors().MaxBy(c => c.GetParameters().Length)!.GetParameters().Select(p => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name!)).ToList()
                : [];
            // a cota ou o fator escrito fora do dicionário dele ("bw" fora de "cotas"): não é algo que o Reação não faça
            var bag = OperationAt(operations, e.Path)?.GetConstructors().MaxBy(c => c.GetParameters().Length)!.GetParameters()
                .FirstOrDefault(p => p.ParameterType.IsGenericType && p.ParameterType.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>));
            if (Nearest(name, fields) is null && bag is not null && e.Path?.Count(c => c == '.') == 1)
                return $"Campo \"{name}\" fora do lugar{at}: ele vai dentro de \"{System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(bag.Name!)}\" ({{\"{name}\": ...}}). Corrija e proponha de novo.";
            if (Nearest(name, fields) is { } guess)
                return $"Campo \"{name}\" não existe nesta operação{at}. Você quis dizer \"{guess}\"? Corrija e proponha de novo.";
            // o campo é de outra operação (o material da barra muda pelo alterar_barras, não pelo trocar_secao): aponta onde ele está
            var elsewhere = Operations.Where(o => o.Value.GetConstructors().MaxBy(c => c.GetParameters().Length)!.GetParameters()
                .Any(p => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(p.Name!) == name)).Select(o => o.Key).Order().Take(5).ToList();
            return $"Campo \"{name}\" não existe nesta operação{at}" + (fields.Count > 0 ? $"; os campos dela são: {string.Join(", ", fields)}." : ".")
                + (elsewhere.Count > 0 ? $" O campo {name} existe em {string.Join(", ", elsewhere)}: se é o que o usuário pediu, proponha por uma delas." : Tell);
        }

        var missing = MissingRequired.Match(e.Message);
        if (missing.Success)
            return $"Falta {missing.Groups[2].Value.Replace("'", "\"")}{at}. Pergunte ao usuário; não suponha o valor.";
        if (e.Message.Contains("discriminator", StringComparison.OrdinalIgnoreCase))
            return $"Toda operação precisa do campo \"tipo\"{at}.";
        // recusa já escrita por um dos conversores de EngineerShapes
        if (e.Message.StartsWith("Valor \"", StringComparison.Ordinal) || e.Message.StartsWith("Este campo", StringComparison.Ordinal))
            return e.Message.Replace(";", at + ";", StringComparison.Ordinal);
        if (ValueAt(operations, e.Path) is { ValueKind: System.Text.Json.JsonValueKind.String } word && !(word.GetString() ?? "").Any(char.IsDigit))
            return $"Valor \"{word.GetString()}\" não é número{at}: escreva o número que o usuário quis dizer (\"quadrada\" = 4 lados); se não for claro, pergunte ao usuário.";
        if (ValueAt(operations, e.Path) is { ValueKind: System.Text.Json.JsonValueKind.String } text)
            return $"Valor \"{text.GetString()}\" com formato errado{at}: escreva só o número, com ponto decimal e na unidade do modelo (m, kN, kN/m, kN/m²). " +
                "Se o usuário deu outra unidade (cm, tf, kgf), converta e mostre a conversão na justificativa; se não deu unidade, pergunte.";
        return $"Valor com formato errado{at}: confira número, texto ou lista na descrição de reacao_propor.";
    }

    /// <summary>O nome conhecido mais perto (sem acento, maiúscula, espaço ou hífen, e até 3 letras trocadas), ou nulo.</summary>
    internal static string? Nearest(string name, IEnumerable<string> known) => ProposalNames.Nearest(name, known);

    private static Type? OperationAt(System.Text.Json.JsonElement? operations, string? path)
    {
        var index = path is null ? null : System.Text.RegularExpressions.Regex.Match(path, @"^\$\[(\d+)\]") is { Success: true } m ? int.Parse(m.Groups[1].Value) : (int?)null;
        return operations is { ValueKind: System.Text.Json.JsonValueKind.Array } ops && index < ops.GetArrayLength()
            && ops[index.Value].ValueKind == System.Text.Json.JsonValueKind.Object && ops[index.Value].TryGetProperty("tipo", out var tipo)
            && tipo.ValueKind == System.Text.Json.JsonValueKind.String && Operations.TryGetValue(tipo.GetString()!, out var type) ? type : null;
    }

    private static System.Text.Json.JsonElement? ValueAt(System.Text.Json.JsonElement? root, string? path)
    {
        if (root is not { } node || path is null || !path.StartsWith('$'))
            return null;
        foreach (System.Text.RegularExpressions.Match step in System.Text.RegularExpressions.Regex.Matches(path[1..], @"\[(\d+)\]|\.([^.\[]+)|\['([^']+)'\]"))
        {
            if (step.Groups[1].Success)
            {
                var i = int.Parse(step.Groups[1].Value);
                if (node.ValueKind != System.Text.Json.JsonValueKind.Array || i >= node.GetArrayLength()) return null;
                node = node[i];
            }
            else
            {
                var key = step.Groups[2].Success ? step.Groups[2].Value : step.Groups[3].Value;
                if (node.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
                var hit = node.EnumerateObject().FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
                if (hit.Value.ValueKind == System.Text.Json.JsonValueKind.Undefined) return null;
                node = hit.Value;
            }
        }

        return node;
    }

    [McpServerTool(Name = "reacao_propor", Destructive = false, Idempotent = false)]
    [Description("Propõe alterações ao modelo aberto no aplicativo. A proposta aparece na tela como diferença e só entra no modelo se o usuário aprovar. " +
        "Use só dados de entrada vindos do pedido do usuário (geometria, cargas, escolha de seção): nunca resultado de cálculo ou de verificação, que é do solver. " +
        "Operações (campo \"tipo\", sempre o primeiro): acrescentar_no {x,y,z} em m; mover_no {no,x,y,z}; trocar_secao {barras,secao}; " +
        "acrescentar_caso {nome, natureza: permanente|variavel|vento|temperatura|excepcional|sismo, pesoProprio (só permanente)}: caso vazio; γ e ψ ficam com a NBR 8681; " +
        "acrescentar_carga_nodal {caso,nos,fx,fy,fz,mx,my,mz} em kN e kN·m, eixos globais; " +
        "acrescentar_carga_barra {caso, barras, valor em kN/m, direcao X|Y|Z globais (padrão Z, para cima: peso é negativo) ou x|y|z locais}: carga uniforme; " +
        "cargas_parede {caso, cota em m, vigas [{barra, de, ate em m a partir do início da barra, peso em kN/m para baixo}], lajes [{laje, x1, y1, x2, y2 em m, peso em kN/m para baixo}]}: peso das paredes de um nível num caso permanente só delas; troca as que o caso já tem no nível (do IFC, prefira reacao_propor_cargas_paredes); " +
        "escada {inicio [x,y,z] no apoio de baixo e fim [x,y,z] no de cima, no meio da largura, em m; largura, espelhos (quantidade), espessura em m; patamarInicio, patamarFim em m; revestimento e uso em kN/m²; fck; bitola em m; noTerreno; casoPermanente, casoUso; escada (número, para trocar); nome}: lance de concreto biapoiado sem rigidez, com as reações na viga ou laje de cada ponta (em L ou U, um lance por trecho); remover_escada {escada}; " +
        "armadura_laje {laje, inferiorX, inferiorY, superiorX, superiorY {diametro, espacamento em m}, nos eixos locais da placa}: malha adotada da laje de concreto; o que faltar fica automático; sem nada, volta à automática; " +
        "acrescentar_pano {contorno [[x,y,z],...] em m, vao [x,y,z] (opcional: pano numa direção), caso e valor em kN/m² (opcionais, vertical, peso negativo), barras (opcional: só estas barras do plano recebem a carga, como o oitão pendurado no banzo)}: pano de carga sem rigidez; o gerar_vento põe as pressões nos panos, então feche paredes e cobertura com panos antes; " +
        "carga_laje {caso, lajes [números], valor em kN/m² na vertical (peso negativo)}; carga_biblioteca {item (identificador de reacao_biblioteca_cargas), barras (em linha, vigas) ou lajes/panos (por área), fator em m (altura da parede ou espessura, quando a tabela dá kN/m² para viga ou kN/m³), caso (opcional, da mesma natureza do item; vazio cria um), substituir}: carga da NBR 6120 com o valor da tabela e o item gravado na carga, como Cargas > Biblioteca; prefira-a a carga_laje/acrescentar_carga_barra quando a carga é de tabela; abertura {contorno [[x,y,z],...]}: abertura na laje que contém o contorno; " +
        "gerar_combinacoes {}: combinações da NBR 8681 pelas naturezas dos casos, como o botão Gerar da tabela (troca as geradas, mantém as do usuário); " +
        "acrescentar_barra {xi,yi,zi,xf,yf,zf,secao,material, opcionais tipoBarra: portico|trelica|contraventamento|escora, funcao: generica|pilar|viga|diagonal|terca|tirante, rotacao em graus, torcao (fator da rigidez à torção, 0–1), insercao: topo|centro|base (ponto de inserção do desenho; topo = viga sob a laje), face: esquerda|direita (de quem vai do início ao fim) ou +x|-x|+y|-y (viga horizontal alinhada à face dos pilares das pontas, como viga de borda; só desenho, o cálculo segue pelo eixo; na tela a viga vai sempre de face a face dos pilares)} por coordenadas; liga-se ao que toca (barras de pórtico se dividem nos nós e cruzamentos); " +
        "perfil {designacao, forma (U-dobrado, UE-dobrado, tubo-circular, tubo-retangular, I, L, chata, redondo...), cotas em mm com os nomes do cadastro (U-dobrado: bw, bf, t, ri; tubo-circular: d, t)}: perfil fora do catálogo, como o cadastro de perfis do usuário; depois vale como secao; " +
        "criterio_aco {barras, opcionais flambagemY e flambagemZ (m) ou ky e kz, lb (m) ou travamentos (posições em m a partir do nó inicial), flecha (L/n: n), preTensionado (tirante sem limite de esbeltez), semFlambagem, mesa ambas|superior|inferior (qual mesa o lb ou os travamentos seguram; a laje sobre a viga trava só a superior)}: critérios da janela Tipo de barra; o que faltar fica como está; " +
        "acrescentar_combinacao {nome, fatores {\"nome do caso\": fator}}: combinação do usuário (a do memorial que ele trouxe), mantida por gerar_combinacoes; nome começando por ELS é de serviço; " +
        "alterar_barras {barras, e só o que muda: secao, material, tipoBarra, funcao, rotacao, rotulas (ambas, inicio, fim ou nenhuma: flexão solta nas pontas, torção presa)}; " +
        "diafragma {cotas (m)}: diafragma rígido no plano de cada piso, com os nós da cota (a laje trava o piso); " +
        "viga_mista {barras, criterio (nome; criado se não existir), espessura (m, acima da fôrma), fck (MPa), distancia (m entre a viga e as vizinhas), conectores (do apoio ao meio do vão), opcionais laje (perpendicular, paralela ou macica), alturaForma (m, obrigatória com fôrma), diametroConector (m, 0.019), fuConector (MPa, 415), escorada (false)}: viga mista do Anexo L da NBR 8800, como o gerador de prédio grava; " +
        "seção composta em trocar_secao, acrescentar_barra e alterar_barras (em vez de secao, composta) e em gerar_portico (compostaPilar e compostaViga, em vez de secaoPilar e secaoViga): {perfil, disposicao (nome do catálogo ou do código, ex. \"Dupla em T\" ou DoubleTee), ligacao (ex. soldada, presilhas), dados em mm (ex. separation), segundoPerfil}; " +
        "as propriedades da composta saem do catálogo, nunca calcule; se a disposição ou o dado estiver errado, a resposta lista as opções; material: do modelo, aço do catálogo (MR250) ou concreto pela classe (C30, ou C30 pré-moldado) ou madeira pela classe da NBR 7190 com o G dado pelo engenheiro (D30 G=750 MPa; pergunte o G, nunca estime). Sem limite de operações; " +
        "definir_apoio {pontos:[[x,y,z]],apoio: engaste|rotula|livre}; gerar_portico {vaos,alturas,secaoPilar,secaoViga,material,apoio,direcao: X|Y,x,y,z}; " +
        "gerar_galpao {vao (ao longo de X), modulos (ao longo de Y), alturaPilar, alturaCumeeira, tercas (trechos por água), secaoPilar, secaoViga, secaoTerca, secaoContraventamento, material, apoio, x,y,z, ponte (opcional) {altura (eixo da viga de rolamento), secaoViga, distanciaRodas, cargaMaxRoda, cargaMinRoda (kN por roda, sem impacto), cargaIcada, pesoTrole, pesoTotal (só cabine), operacao pendente|cabine, regime leve|moderado|pesado|severo (leve: flecha L/750; pesado L/1000; severo L/1250, NBR 8800 Tabela B.1), afastamento (0.5 m do pilar), passo (opcional, m entre posições; sem ele só as posições críticas de cada vão)}: os dados são da ponte do usuário; impacto e forças horizontais saem da NBR 6120; naves (1; iguais, lado a lado em X), mezanino (opcional, na 1ª nave junto da parede esquerda) {largura, altura, secaoViga, secaoPilar}, tesoura (opcional: tesoura treliçada no lugar das vigas; até 2 naves, sem mezanino e sem ponte) {altura (no apoio, m), secaoDiagonal (vazio = a do contraventamento), modelo pratt|howe|warren}, umaAgua (false; true: uma água só, uma nave, beiral alto à direita em X máximo na alturaCumeeira)}: pórticos de duas águas (ou de uma), terças e contraventamento em X nos módulos das pontas; " +
        "gerar_torre {lados (3 triangular, 4 quadrada), larguraBase, larguraTopo (face, m; menor no topo = afunilada), altura, paineis, diagonal: x|simples|k, secaoMontante, secaoDiagonal, secaoHorizontal (vazio = a da diagonal), material, x,y,z (centro da base), apoio rotula|engaste|livre}: torre treliçada, montantes e horizontais de pórtico e diagonais rotuladas; " +
        "copia_polar {barras [números], copias, angulo (graus entre cópias), centro [x,y,z] (origem), eixo [x,y,z] (vertical)}: matriz polar das barras, com nós e apoios; nós que caem sobre nós existentes se fundem (galhos de árvore, faces de torre, cúpulas); " +
        "gerar_trelica {modelo: pratt|howe|warren, vao, paineis (par; na warren cada painel é meio módulo), alturaApoio, alturaMeio (igual: banzos paralelos; maior: banzo curvo; alturaApoio 0: triangular), secaoBanzo, secaoDiagonal, material, direcao: X|Y, x,y,z, banzo curvo|reto (reto: duas águas retas), apoios (true; false para a tesoura sobre pilares: sem apoio, ligada às barras que passam pelos nós, banzos contínuos), rigida (false; true: todas as barras de pórtico, nós soldados)}: barras rotuladas, rótula fixa no início e móvel no fim (num modelo espacial, a treliça e o pórtico planos ficam sem travamento fora do plano e o cálculo acusa mecanismo: trave com barras ou apoios, ou peça ao usuário um modelo plano); " +
        "gerar_portico_espacial {vaosX, vaosY, alturas, secaoPilar, secaoViga, material, apoio, x,y,z}: pilares em cada cruzamento de eixos e vigas nas duas direções em cada nível; " +
        "gerar_predio_aco {vaosX, vaosY, alturas, secaoPilar, secaoViga (principais em X e vigas em Y), secaoSecundaria, secaoContraventamento, material, apoio (padrão rotula), secundarias (por vão, padrão 2), vaosContraventadosX, vaosContraventadosY (índices dos vãos com X nas fachadas; padrão o do meio), laje {alturaForma, espessuraCapa (m), fck (MPa), diametroPino, fuPino, espacamentoPinos} para viga mista, x,y,z}: prédio de aço com vigas rotuladas, diafragma e um pano de carga por vão em cada piso, apoiado nas secundárias (com laje, no lugar dos panos de piso, a laje de steel deck em cada vão, com o peso dela no peso próprio: a carga de uso vai por carga_laje); carga_pano {caso, valor (kN/m² em Z, negativo para baixo), panos (ids; sem eles, todos os panos horizontais)}; " +
        "cabo_laje {laje, nome, tracado [[x,y,z]] no plano da laje, excentricidades (m, uma por ponto, positiva para o lado da normal), forca (kN no macaco), caso (das cargas equivalentes), area (m², total), atrito, ondulacao (1/m), cravacao (m), encurtamentoElastico e perdasProgressivas (frações), duasPontas, aderente, grau completa|limitada|parcial, fptk (MPa)}: cabo de pós-tração do projeto do usuário; " +
        "gerar_grelha {vaosX, vaosY, secaoViga, material, apoio (padrão rotula, em todo o contorno), x,y,z}: vigas nas duas direções no nível z; " +
        "gerar_vento {v0 (m/s; 0 para ler das isopletas com latitude e longitude em graus, do local que o usuário deu: o V0 lido aparece na diferença para ele conferir), cpi (lista, ex. [0.2, -0.3]), opcionais s1 (1), categoria I a V (II), classe A|B|C (automática), grupoS3 1 a 5 (2), direcoes em graus múltiplos de 90 ([0,90,180,270]), panos (todos), edicao (NBR6123:2023), atrito (C_f das superfícies paralelas ao vento; omitido = padrão do gerador, 0 desliga), excentricidade (true gera também os casos com a excentricidade de 6.1.4)}: grava os dados do vento e gera um caso por direção e Cpi sobre os panos de carga, pela NBR 6123 (sem panos no modelo, ou com panos [], grava só os dados, para vento_barras e vento_dinamico); a pressão de cada pano sai do gerador, nunca calcule. Os dados (V0, S1, categoria, grupo, Cpi) são do engenheiro: pergunte o que faltar; " +
        "definir_imperfeicao {direcao +X|-X|+Y|-Y|todas|nenhuma, razao (333 = h/333)}: imperfeição geométrica por desaprumo do cálculo; todas = as quatro direções num cálculo só, com as combinações geradas de novo e o pior caso em cada barra; " +
        "acrescentar_caso_sismico {nome, espectro de um destes jeitos: NBR 15421 por agG (ag/g da zona, até 0.15), classeTerreno A a E, categoria de utilização 1 a 3 (1) e sistema da Tabela 6 (ex. portico-aco-usual, portico-concreto-usual, trelica-aco-usual; dele saem R e Cd); ou espectroDe (nome de outro caso sísmico do modelo); ou periodos (s) e aceleracoes (m/s²) que o usuário informar; opcionais fatorX (1), fatorY (1), fatorZ (0), direcoes srss|percent30 (srss), amortecimento (0.05)}: caso de espectro de resposta; a aceleração sai da norma, com escala I/R. Zona, classe, categoria e sistema são do engenheiro: pergunte o que faltar e nunca invente pontos do espectro; " +
        "importar_csv {csv: o texto no formato de reacao_csv, que o usuário deu}: nós, barras, apoios e cargas entram num modelo vazio (sem nós nem casos); não monte nem altere números do CSV; " +
        "acrescentar_placa {contorno [[x,y,z],...] em m, espessura (m), material, malha (0.5 m), elemento laje|parede, alinhamento topo|meio|base (onde o contorno fica na espessura, só desenho; topo = laje com o topo no nível)}: laje ou parede pelo contorno que o usuário deu; a parede fica num plano vertical; " +
        "cor_caso {caso (nome), cor #RRGGBB ou nula para automática}: cor do caso de carga na tela; " +
        "acrescentar_ligacao {ligacao chapa_cisalhamento|cantoneiras|chapa_extremidade, no, apoio (barra que apoia), apoiada (barra apoiada), face mesa|alma|viga, e as peças em m: chapa {espessura, largura, altura, aco}, cantoneiras {abaViga, abaApoio, espessura, comprimento, aco}, parafusos e parafusosApoio {diametro, material (ex. ASTM F3125 A325), linhas, colunas, espacamento, gabarito, borda, extremidade, roscaNoPlano}, solda, soldaMesas e soldaAlma {perna, comprimento, fw em MPa (485)}}: ligação de aço no nó; as duas barras terminam no nó; as medidas são do usuário: pergunte o que faltar e nunca invente; " +
        "tipo_laje {laje (número da placa), sistema macica|nervurada|trelicada|vigota|vigota_protendida|alveolar|steel_deck|protendida|pre_laje, direcao [x,y,z] no plano da laje (tipos de uma direção e pré-laje), duasDirecoes, em m: entreEixo (na pré-laje, a distância entre treliças), larguraNervura, alturaTotal, capa (mesa, capa ou concreto sobre a chapa), faixa; enchimento (cubeta ou bloco do catálogo de lajes), produto (treliça, vigota, painel alveolar ou chapa do catálogo), colaborante (steel deck)}: a pré-laje é maciça da espessura da placa, com a capa concretada na obra; na nervurada com cubeta, entre-eixo e nervura saem do catálogo pela altura da fôrma; no alveolar, peso e inércia do painel. Os nomes e medidas são do usuário; " +
        "agrupar_barras {nome, barras [ids]}: grupo de barras com as propriedades da primeira; mudar uma muda as outras; " +
        "unir_peca {barras [ids], nome (opcional, P1, P2...)}: barras alinhadas em cadeia viram uma peça verificada como um elemento só; " +
        "ligacoes_projeto {modo: escolher (tipo mais leve que atende em cada encontro e apoio sem ligação) | padronizar (o mesmo, juntando detalhes repetidos) | refazer (troca as gravadas que não passam, com o mesmo número), folga (0.10: peso a mais aceito na padronização)}: as ligações do projeto inteiro pelo cálculo, como o quadro Ligações do projeto da janela de Ligações; precisa de combinações; o que fica sem tipo que atenda vem com o motivo; " +
        "gerar_passarela {vao, paineis, altura, largura, material, modelo pratt|howe|warren, secaoBanzo, secaoDiagonal, secaoTransversina (vazias = tubos da galeria da tela), piso (1 kN/m²), multidao (5 kN/m²), x,y,z}: passarela de pedestres em treliça com piso, casos permanente e de multidão e massa do modal para a vibração; " +
        "segunda_ordem {pDelta (true), rigidezUnica}: liga o P-Delta nas combinações (Análise > Critérios do cálculo); a diferença diz se falta a imperfeição; " +
        "dimensionar_sapatas {solo (kPa), fck (MPa), aterro (m), nos [ids] (todos os apoios sem fundação), pilar [ap, bp] (m; senão a seção), cobrimento}: a sapata isolada mais econômica que atende em cada apoio sem fundação, de altura constante ou piramidal (Otimizar as sapatas da janela de Fundações); solo, fck e aterro vêm do usuário; o que não fecha vem como nota; " +
        "vibracao_piso {barras (vigas mistas), larguraPiso (m, na direção das vigas principais), amortecimento (0.02), aceleracaoLimite (m/s², 0.05), massaPiso (kg/m²; omitida, sai das cargas)}: dados de vibração do piso da viga mista (Tipo de barra); os números vêm do usuário; " +
        "mascara {arquivo (caminho completo .dwg, .dxf ou .ifc), escala (m por unidade do desenho; obrigatória no DWG/DXF), origem [x,y,z]}: põe o desenho como máscara (Arquivo > Máscara); " +
        "gerar_ligacoes {soldada (false = parafusada), rigida (false = articulada), nos [ids] (todos se omitido), emendas}: ligações clássicas que faltam, pelo gerador da janela de Ligações, com os valores iniciais dele; " +
        "modelo_ligacao {modelo chapa_cisalhamento|cantoneiras|chapa_extremidade|chapa_extremidade_estendida|viga_soldada|chapas_mesas|tes_mesas|cantoneira_assento|assento_enrijecido|te_assento|te|joelho, ligacao (número, para trocar a existente) ou no, apoio, apoiada e face mesa|alma|viga}: modelo pronto da biblioteca de Ligações com os valores iniciais dele; o que não serve é recusado com a lista dos que servem; " +
        "fundacao {elemento sapata|divisa|associada|bloco, pilares [{no (nó com apoio), ap, bp}], a, b, altura, cobrimento (0.05) em m, fck em MPa, solo (tensão admissível, kPa; sapatas), rotacao (graus do eixo a a partir de +X), deslocamento [x,y] do centro em relação ao primeiro pilar, noAlavanca (divisa), vigaAlavanca [largura, altura] em m (divisa), estacas [[x,y],...] do centro do bloco, diametroEstaca (m), cargaEstaca (kN), aco, fundacao (número, para trocar), aterro (m de terra sobre a fundação), pesoAterro (kN/m³), calice [embutimento, parede, folga] em m (pilar pré-moldado, sapata ou bloco: ap e bp seguem os do pilar, o nó fica no topo do colarinho e altura é a espessura sob o pilar; [] tira), interfaceCalice lisa|rugosa (padrão)|chaves}: grava a fundação como a janela de Fundações; " +
        "armadura {barra (de concreto), inferior e superior (viga) ou longitudinal (pilar) {quantidade, diametro em m}, estribos {diametro, espacamento em m, ramos}}: armadura adotada; o que faltar fica automático; sem nada, volta toda à automática. As medidas são do usuário: pergunte o que faltar e nunca invente; " +
        "dimensionar_aco {grupos tipo|usuario (tipo)}: troca cada grupo de barras de aço pelo perfil mais leve da família do catálogo que atende, pelo verificador do Reação, com o cálculo refeito até os grupos pararem de mudar (o botão Mais leve por grupo); a diferença traz perfil e massa antes e depois e os grupos que nenhum perfil atende; um passo só de desfazer; " +
        "vento_dinamico {edificacao, ca, direcao 0|90|180|270 (0), largura?}: caso de vento dinâmico da NBR 6123:2023 (9.4, método discreto) pelo mesmo cálculo da tela Carregamentos > Vento dinâmico, com V0, S1, S3 e categoria do vento do projeto (exige vento definido) e a modal com as massas da configuração ou dos casos permanentes; edificacao é o id da Tabela 31 (concreto-aporticado, concreto-com-cortinas, torre-concreto-variavel, torre-concreto-uniforme, edificio-aco-soldado, torre-aco-uniforme, madeira), de onde sai ζ; ca é o coeficiente de arrasto, que o usuário informa (não invente); a diferença traz modo, frequência, ξ, forças por cota e avisos; só um modo, sem resposta transversal, e as combinações não mudam. " +
        "vento_barras {barras, arranjo trelicas|torre_quadrada|torre_triangular|isoladas (trelicas), direcoes em graus ([0, 90]), acrescimo (m, só isoladas: largura que a seção não tem, como cordão de luzes ou cabos) e barrasAcrescimo (padrão todas)}: vento direto nas barras (NBR 6123, Seção 8) pelo mesmo cálculo da tela de cálculos do vento, com a pressão do vento do projeto (exige vento definido); um caso por direção no grupo alternativo Vento nas barras; a diferença traz área de sombra e avisos (cantoneira, T, Z e cartola têm limites na norma). " +
        "criterio_concreto {opcoes: chaves concrete.* da janela Configurações do concreto, com ou sem o prefixo (ex.: exposure 1 a 4, cover em m, humidity %, loadingAge dias, fireMinutes, floorFrequency Hz, stockLength m, beam.equalBars m, slab.deflection L/, maxSteelRatio %, barDiameters \"10;12.5;16\"; valor vazio volta ao padrão; chave errada é recusada com sugestão), naoLinearidade (15.7.3; fatorViga, fatorPilar, fatorLaje), torcaoReduzida (vigas a 15 %), flechaViga e flechaParede (denominador L/; 0 = não verifica), lajesSemContinuidade, torcaoLaje (0–1), noRigido e pilarAlongado (nó viga–pilar)}: configurações do concreto do projeto, gravadas em todos os critérios de concreto; o que faltar fica como está. " +
        "criterio_madeira {barras (de madeira), carregamento 1 a 5 (permanente, longa, média, curta, instantânea), umidade 1 a 4, colada (MLC)}: critérios da NBR 7190-1 na barra; o que faltar fica como está. " +
        "remover {barras [números], lajes [números]}: apaga barras e lajes com as cargas delas (os nós ficam); só quando o usuário pedir para tirar. " +
        "choque_veiculo {barras (pilares ao alcance dos veículos), categoria I a V (garagem, Tabela 13) ou sem-protecao|guia-ate-15|guia-15-a-50 (ao lado de via, Tabela 14), fluxo x|y, rampa (false; junto à descida de rampa, em dobro), distancia (m, à via), piso (cota em m; sem ela, o pé do pilar)}: casos excepcionais de choque da NBR 6120:2019 (6.6.1), quatro por pilar; a categoria, o fluxo e quais pilares são do usuário: pergunte. " +
        "empuxo_parede {paredes [números das placas de parede], k (repouso 1 − sen φ; 1 na água), gama (kN/m³), sobrecarga (kN/m² no terreno, 0), nivel (cota em m; sem ela, o topo da parede), lencol (cota em m; sem ela, sem lençol), paraFora (false; true na água dentro de reservatório), caso (Empuxo)}: empuxo de terra ou de água que cresce com a profundidade, em cortina de subsolo; aplicar de novo refaz o das mesmas paredes; solo, sobrecarga e lençol são do usuário: pergunte. " +
        "reservatorio {contorno [[x, y, z] dos cantos da base, no plano da laje], litros, pesoVazio (kN da caixa vazia e da base, 0), caso (Reservatório)}: caixa d'água ou reservatório na laje: pano na base com (10 kN/m³ · volume + peso vazio)/área, num caso variável com ψ = 1,0 (NBR 8681, silos e reservatórios); volume e peso da caixa são do usuário: pergunte. " +
        "concentrada_cobertura {barras [terças, ripas ou banzos], casoDistribuida (caso da sobrecarga distribuída da cobertura), caso (Concentrada na cobertura)}: 1 kN para baixo no meio de cada terça inteira (peça), com 0,5 kN para cima nas pontas para não descer aos pórticos (NBR 6120:2019, 6.4), num caso variável alternativo ao da distribuída. " +
        "pisos_reducao {pisos [{cota (m), uso, reduzivel}]}: uso de cada piso na redução da sobrecarga da NBR 6120:2019 (6.12), como a tabela da tela; só os pisos informados mudam; é consulta (o cálculo segue com a carga cheia), lida por reacao_reducao_sobrecarga; o uso é do usuário: pergunte. " +
        "Em toda operação com \"barras\", em vez dos números vale uma palavra (todas, vigas, pilares, diagonais, tercas, tirantes) ou um filtro {funcao, secao, cota (m), eixoX, eixoY (m), aproveitamentoMin (1 = 100 %)}, critérios somados; a diferença mostra quantas barras o filtro pegou: leia a contagem ao usuário antes de ele aprovar. " +
        "Se o pedido tiver duas leituras (eixo local ou global, cm ou m, qual grupo de barras), pergunte ao usuário ou diga na justificativa qual leitura adotou. " +
        "Se nenhuma operação faz o que o usuário pediu, diga que o Reação ainda não faz isso; não monte uma aproximação com outras operações sem ele pedir.")]
    public static ProposalReply Propose(
        McpServer server,
        [Description("O pedido do usuário de onde vêm os valores, mostrado na tela junto da diferença")] string justificativa,
        [Description("Operações, na ordem em que serão aplicadas")] ProposalOperation[] operacoes)
    {
        var client = server.ClientInfo?.Name ?? "assistente";
        // barras citadas por filtro: trocadas pelos números do modelo aberto, com a contagem junto do pedido na tela
        if (operacoes.Any(HasSelection))
        {
            Proposal resolved;
            try
            {
                resolved = Proposal.Create(ReadTools.OpenWithFile(null).Document, client, justificativa, operacoes);
            }
            catch (ProposalException e)
            {
                throw new McpException(e.Message);
            }

            justificativa += " (" + string.Join("; ", resolved.Changes.SelectMany(c => c).Where(c => c.Alvo == Proposal.SelectionTarget).Select(c => $"{c.Antes}: {c.Depois}")) + ")";
            operacoes = [.. resolved.Operations];
        }

        var r = Send(new ChannelRequest("propor", client, justificativa, operacoes));
        return new ProposalReply(r.Id!, r.Situacao!, r.Alteracoes ?? [],
            "A proposta está pendente: o usuário aprova ou recusa na tela. Consulte com reacao_situacao_proposta.");
    }

    private static bool HasSelection(ProposalOperation op) =>
        op.GetType().GetProperties().Any(p => p.PropertyType == typeof(IReadOnlyList<int>) && p.GetValue(op) is MemberSelection);

    [McpServerTool(Name = "reacao_situacao_proposta", ReadOnly = true, Idempotent = true)]
    [Description("Situação de uma proposta: Pendente, Aplicada, AplicadaEmParte (com os itens aplicados), Recusada ou Desatualizada (o modelo mudou antes da aprovação).")]
    public static ProposalStatusReply Status([Description("Identificador devolvido por reacao_propor")] string id)
    {
        var r = Send(new ChannelRequest("situacao", Id: id));
        return new ProposalStatusReply(r.Id!, r.Situacao!, r.Aplicadas ?? []);
    }

    [McpServerTool(Name = "reacao_analisar_proposta", ReadOnly = true, Idempotent = true)]
    [Description("Calcula com o solver o modelo como está e como ficaria com as operações, sem alterar nada nem criar proposta, e compara, em cada caso, combinação e envoltória, " +
        "o maior deslocamento, o maior esforço normal, cortante e momento nas barras e a maior reação de apoio; em Verificacoes, as barras cujo aproveitamento mais mudou, com o de antes e o de depois, a verificação que governa (item da norma e combinação) e quantas barras não atendem antes e depois. Repita os números como vieram, citando o motor. " +
        "É a ferramenta de \"o que muda se...\" (vento de 40 m/s, outra seção, outra carga): monte a operação da mudança e cite a barra, a combinação e o item que vierem. " +
        "Use antes de reacao_propor para mostrar o efeito ao usuário. As operações têm o mesmo formato de reacao_propor.")]
    public static ProposalAnalysis Analyze(
        [Description("Operações, no formato de reacao_propor")] ProposalOperation[] operacoes,
        [Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        Proposal proposal;
        try
        {
            proposal = Proposal.Create(document, "análise", "", operacoes);
        }
        catch (ProposalException e)
        {
            throw new McpException(e.Message);
        }

        var (then, states, checks) = AssistantReports.CompareWithChecks(document, proposal.Preview);
        var combinations = then.States.Count(st => st.Kind == Reacao.Editor.Results.ResultKind.Combination);
        return new ProposalAnalysis(source, then.Engine.Name, then.Engine.Version, proposal.Changes, states, ReadTools.Messages(then), checks,
            combinations > AssistantReports.MaxCombinationsCompared
                ? $"{combinations} combinações: em Estados vêm só os casos e a envoltória (que cobre todas as combinações); as combinações uma a uma ficam fora."
                : null);
    }

    internal static ChannelResponse Send(ChannelRequest request)
    {
        var r = AssistantChannel.SendAsync(request, ReadTools.PipeName).GetAwaiter().GetResult()
            ?? throw new McpException("O aplicativo Reação não está aberto: propostas só valem para o modelo aberto, e a aprovação é na tela.");
        return r.Ok ? r : throw new McpException(r.Erro ?? "O aplicativo recusou o pedido.");
    }
}

/// <summary>Resposta de <c>reacao_propor</c>: identificador, situação e a diferença de cada operação.</summary>
public sealed record ProposalReply(string Id, string Situacao, IReadOnlyList<IReadOnlyList<ProposalChange>> Alteracoes, string Aviso);

/// <summary>Resposta de <c>reacao_situacao_proposta</c>.</summary>
public sealed record ProposalStatusReply(string Id, string Situacao, IReadOnlyList<int> Aplicadas);

/// <summary>Resposta de <c>reacao_analisar_proposta</c>: a diferença das operações e a comparação feita pelo solver.</summary>
public sealed record ProposalAnalysis(string Arquivo, string Motor, string Versao, IReadOnlyList<IReadOnlyList<ProposalChange>> Alteracoes,
    IReadOnlyList<StateComparison> Estados, IReadOnlyList<MessageInfo> Mensagens, CheckChanges? Verificacoes = null, string? Aviso = null);
