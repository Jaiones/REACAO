"""Cliente Python do Reação (ADR 0094).

Fala com o aplicativo aberto pelo canal local do usuário, o mesmo do servidor MCP (ADR 0091). Tudo o que o script
manda vira proposta: aparece na tela como diferença e só entra no modelo se o usuário aprovar. Só biblioteca padrão.

Uso:
    import reacao
    modelo = reacao.documento()
    pid, alteracoes = reacao.propor("pórtico de dois vãos", [reacao.portico([5, 4], [3, 3], "W 200 x 26,6", "W 250 x 32,7", "MR250")])
    print(reacao.situacao(pid))

Unidades m, kN e kN·m; eixos com Z para cima (docs/convencoes.md).
"""

import errno
import getpass
import json
import os
import socket
import sys
import time


class ErroReacao(Exception):
    """O aplicativo recusou o pedido (a mensagem diz o motivo) ou não está aberto."""


def _canal():
    return os.environ.get("REACAO_CANAL") or f"reacao-assistente-{getpass.getuser()}"


def _ler_linha(ler):
    partes = []
    while True:
        b = ler(1)
        if not b:
            raise ErroReacao("O aplicativo fechou o canal sem responder.")
        if b == b"\n":
            return b"".join(partes).decode("utf-8")
        partes.append(b)


def _uma_vez(mensagem, nome):
    if sys.platform == "win32":
        # Entre um pedido e outro o App recria o pipe, ou ele está ocupado (ERROR_PIPE_BUSY, 231, que o open() do Python
        # devolve como errno 22): espera um pouco antes de desistir.
        limite = time.monotonic() + 2
        while True:
            try:
                f = open("\\\\.\\pipe\\" + nome, "r+b", buffering=0)
                break
            except OSError as e:
                if not (isinstance(e, FileNotFoundError) or e.errno == errno.EINVAL or getattr(e, "winerror", None) == 231):
                    raise
                if time.monotonic() > limite:
                    raise ErroReacao("O aplicativo Reação não está aberto.") from None
                time.sleep(0.05)
        with f:
            f.write(mensagem)
            return _ler_linha(f.read)
    # No Linux e no macOS o .NET implementa o pipe como socket de domínio em $TMPDIR/CoreFxPipe_<nome>.
    caminho = os.path.join(os.environ.get("TMPDIR", "/tmp"), "CoreFxPipe_" + nome)
    # Idem no socket do Linux e do macOS.
    limite = time.monotonic() + 2
    while True:
        s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        try:
            s.connect(caminho)
            break
        except (FileNotFoundError, ConnectionRefusedError):
            s.close()
            if time.monotonic() > limite:
                raise ErroReacao("O aplicativo Reação não está aberto.") from None
            time.sleep(0.05)
    with s:
        s.sendall(mensagem)
        return _ler_linha(s.recv)


def _enviar(pedido):
    mensagem = (json.dumps(pedido, ensure_ascii=False) + "\n").encode("utf-8")
    nome = _canal()
    try:
        linha = _uma_vez(mensagem, nome)
    except (BrokenPipeError, ConnectionResetError):
        # A conexão caiu antes de o App ler o pedido (troca de conexão no App): repetir uma vez não duplica nada.
        linha = _uma_vez(mensagem, nome)
    resposta = json.loads(linha)
    if not resposta.get("ok"):
        raise ErroReacao(resposta.get("erro") or "O aplicativo recusou o pedido.")
    return resposta


def documento():
    """O modelo aberto no aplicativo (com as alterações não salvas), como o dicionário do arquivo .reacao."""
    return json.loads(_enviar({"pedido": "documento"})["json"])


def propor(justificativa, operacoes, cliente=None):
    """Manda as operações como proposta. Devolve (identificador, diferença de cada operação). Nada é aplicado aqui."""
    nome = cliente or "script Python: " + os.path.basename(sys.argv[0] or "interativo")
    r = _enviar({"pedido": "propor", "cliente": nome, "justificativa": justificativa, "operacoes": list(operacoes)})
    return r["id"], r["alteracoes"]


def situacao(identificador):
    """Pendente, Aplicada, AplicadaEmParte, Recusada ou Desatualizada."""
    return _enviar({"pedido": "situacao", "id": identificador})["situacao"]


# ---- relatórios de leitura (os mesmos das ferramentas MCP; os números vêm do solver, da norma ou do catálogo) ----

def _relatorio(pedido, **campos):
    return json.loads(_enviar(dict(pedido=pedido, **{k: v for k, v in campos.items() if v is not None}))["json"])


def verificacoes(barra=None):
    """Verificações das barras nas combinações últimas: as 40 mais solicitadas e a contagem de todas no resumo;
    com o número de uma barra, todas as dela e a trilha."""
    return _relatorio("verificacoes", barra=barra)


def quantitativos():
    """Quantitativos das barras por seção e material, com os totais, calculados pelo catálogo."""
    return _relatorio("quantitativos")


def estabilidade():
    """γz, α e B2 de cada combinação última e direção, com a classificação e a trilha."""
    return _relatorio("estabilidade")


def modal():
    """Períodos e massas participantes dos modos e o cortante na base de cada caso sísmico."""
    return _relatorio("modal")


def csv(resultados=False):
    """O modelo em CSV (texto) e, com resultados=True, os resultados calculados. Devolve (modelo, resultados ou None)."""
    r = _relatorio("csv", resultados=resultados)
    return r["modelo"], r.get("resultados")


def ligacoes():
    """As ligações de aço do modelo: tipo, nó, barras, face, chapa ou cantoneiras, parafusos e soldas (mm)."""
    return _relatorio("ligacoes")["ligacoes"]


def fundacoes():
    """As fundações gravadas e a verificação pela NBR 6118 com as reações do cálculo; e as armaduras editadas."""
    return _relatorio("fundacoes")


def concreto():
    """Quantitativo do concreto (volume, fôrma, aço), flexão das lajes e punção, calculados pelo Reação (NBR 6118)."""
    return _relatorio("concreto")


# ---- operações (o campo "tipo" vem primeiro, como o leitor do aplicativo exige) ----

def no(x, y, z):
    return {"tipo": "acrescentar_no", "x": x, "y": y, "z": z}


def mover_no(numero, x, y, z):
    return {"tipo": "mover_no", "no": numero, "x": x, "y": y, "z": z}


def _opcionais(op, **campos):
    op.update({k: v for k, v in campos.items() if v is not None})
    return op


def barra(inicio, fim, secao, material, tipo_barra=None, funcao=None, rotacao=None):
    """Barra entre dois pontos (x, y, z) em m; usa os nós que já existem nos pontos.

    material: um do modelo, um aço do catálogo (MR250, A572-50...) ou concreto pela classe (C25, C30...; "C30 pré-moldado" para pré-moldado).
    tipo_barra: portico (padrão), trelica, contraventamento (só tração) ou escora (só compressão).
    funcao: generica, pilar (ou poste), viga, diagonal, terca ou tirante.
    rotacao: giro do perfil em graus em torno do eixo da barra.
    """
    (xi, yi, zi), (xf, yf, zf) = inicio, fim
    op = {"tipo": "acrescentar_barra", "xi": xi, "yi": yi, "zi": zi, "xf": xf, "yf": yf, "zf": zf, "material": material}
    return _opcionais(_secao(op, secao), tipoBarra=tipo_barra, funcao=funcao, rotacao=rotacao)


def composta(perfil, disposicao, ligacao=None, dados=None, segundo_perfil=None):
    """Seção composta montada pelo catálogo; use no lugar da designação em barra() e trocar_secao().

    disposicao: rótulo do catálogo ("Dupla em T", "Com chapas nas mesas") ou nome do código (DoubleTee, FlangePlates).
    ligacao: "soldada", "presilhas", "chapas contínuas", "união genérica"...; pode faltar se a disposição só tiver uma.
    dados: dicionário em mm com os nomes do catálogo, por exemplo {"separation": 8, "battenSpacing": 600}.
    As propriedades (área, inércias, torção) são calculadas pelo catálogo, não pelo script.
    """
    return _opcionais({"perfil": perfil, "disposicao": disposicao}, ligacao=ligacao, dados=dados, segundoPerfil=segundo_perfil)


def _secao(op, secao):
    # secao pode ser a designação (texto) ou uma seção composta (dicionário de composta()).
    if isinstance(secao, dict):
        op["composta"] = secao
    elif secao is not None:
        op["secao"] = secao
    return op


def alterar_barras(barras, secao=None, material=None, tipo_barra=None, funcao=None, rotacao=None):
    """Altera barras existentes pelo número; só os campos informados mudam (mesmos valores de barra()).
    secao pode ser a designação ou composta(...)."""
    op = _secao({"tipo": "alterar_barras", "barras": list(barras)}, secao)
    return _opcionais(op, material=material, tipoBarra=tipo_barra, funcao=funcao, rotacao=rotacao)


def apoio(pontos, tipo="engaste"):
    """Apoio nos nós dos pontos: engaste, rotula ou livre."""
    return {"tipo": "definir_apoio", "pontos": [list(p) for p in pontos], "apoio": tipo}


def trocar_secao(barras, secao):
    """secao: designação do catálogo ou do modelo, ou composta(...)."""
    return _secao({"tipo": "trocar_secao", "barras": list(barras)}, secao)


def carga_nodal(caso, nos, fx=0.0, fy=0.0, fz=0.0, mx=0.0, my=0.0, mz=0.0):
    """Carga nodal em kN e kN·m, eixos globais (peso é fz negativo)."""
    return {"tipo": "acrescentar_carga_nodal", "caso": caso, "nos": list(nos),
            "fx": fx, "fy": fy, "fz": fz, "mx": mx, "my": my, "mz": mz}


def caso(nome, natureza, peso_proprio=False):
    """Caso de carga novo: natureza permanente, variavel, vento, temperatura, excepcional ou sismo (γ e ψ pela NBR 8681)."""
    return {"tipo": "acrescentar_caso", "nome": nome, "natureza": natureza, "pesoProprio": peso_proprio}


def carga_barra(caso, barras, valor, direcao="Z"):
    """Carga distribuída em kN/m nas barras: direcao X, Y, Z globais (peso é Z negativo) ou x, y, z locais."""
    return {"tipo": "acrescentar_carga_barra", "caso": caso, "barras": list(barras), "valor": valor, "direcao": direcao}


def pano(contorno, vao=None, caso=None, valor=0.0):
    """Pano de carga pelo contorno [[x, y, z], ...] em m; vao [x, y, z] para uma direção. Recebe o vento gerado
    e, com caso e valor, a carga por área em kN/m² na vertical (peso negativo)."""
    op = {"tipo": "acrescentar_pano", "contorno": [list(p) for p in contorno]}
    if vao is not None:
        op["vao"] = list(vao)
    if caso is not None:
        op.update(caso=caso, valor=valor)
    return op


def carga_laje(caso, lajes, valor):
    """Carga por área em kN/m² nas lajes, na vertical global (peso negativo)."""
    return {"tipo": "carga_laje", "caso": caso, "lajes": list(lajes), "valor": valor}


def armadura_laje(laje, inferior_x=None, inferior_y=None, superior_x=None, superior_y=None):
    """Malha adotada da laje: cada face e direção (eixos locais) como (diametro, espacamento) em m; None = automática."""
    op = {"tipo": "armadura_laje", "laje": laje}
    for nome, malha in (("inferiorX", inferior_x), ("inferiorY", inferior_y), ("superiorX", superior_x), ("superiorY", superior_y)):
        if malha is not None:
            op[nome] = {"diametro": malha[0], "espacamento": malha[1]}
    return op


def abertura(contorno):
    """Abertura na laje pelo contorno [[x, y, z], ...] em m."""
    return {"tipo": "abertura", "contorno": [list(p) for p in contorno]}


def combinacoes():
    """Combinações pela NBR 8681, como o botão Gerar da tabela: troca as geradas e mantém as do usuário."""
    return {"tipo": "gerar_combinacoes"}


def portico(vaos, alturas, secao_pilar, secao_viga, material, apoio="engaste", direcao="X", origem=(0.0, 0.0, 0.0)):
    """Gerador de pórtico plano: vãos e alturas dos pavimentos em m, ao longo de X ou de Y.
    secao_pilar e secao_viga: designação ou composta(...)."""
    x, y, z = origem
    op = {"tipo": "gerar_portico", "vaos": list(vaos), "alturas": list(alturas), "material": material,
          "apoio": apoio, "direcao": direcao, "x": x, "y": y, "z": z}
    for campo, secao in (("Pilar", secao_pilar), ("Viga", secao_viga)):
        op["composta" + campo if isinstance(secao, dict) else "secao" + campo] = secao
    return op


def galpao(vao, modulos, altura_pilar, altura_cumeeira, tercas, secao_pilar, secao_viga, secao_terca,
           secao_contraventamento, material, apoio="engaste", origem=(0.0, 0.0, 0.0)):
    """Gerador de galpão de duas águas: vão ao longo de X e módulos ao longo de Y, em m; tercas = trechos por água.
    Contraventamento em X na cobertura e nas paredes laterais dos módulos das pontas."""
    x, y, z = origem
    return {"tipo": "gerar_galpao", "vao": vao, "modulos": list(modulos), "alturaPilar": altura_pilar,
            "alturaCumeeira": altura_cumeeira, "tercas": tercas, "secaoPilar": secao_pilar, "secaoViga": secao_viga,
            "secaoTerca": secao_terca, "secaoContraventamento": secao_contraventamento, "material": material,
            "apoio": apoio, "x": x, "y": y, "z": z}


def trelica(modelo, vao, paineis, altura_apoio, altura_meio, secao_banzo, secao_diagonal, material, direcao="X",
            origem=(0.0, 0.0, 0.0)):
    """Gerador de treliça plana: modelo pratt, howe ou warren; vão em m em painéis iguais (número par).
    Alturas iguais: banzos paralelos; a do meio maior: banzo curvo; altura_apoio 0: triangular."""
    x, y, z = origem
    return {"tipo": "gerar_trelica", "modelo": modelo, "vao": vao, "paineis": paineis, "alturaApoio": altura_apoio,
            "alturaMeio": altura_meio, "secaoBanzo": secao_banzo, "secaoDiagonal": secao_diagonal, "material": material,
            "direcao": direcao, "x": x, "y": y, "z": z}


def portico_espacial(vaos_x, vaos_y, alturas, secao_pilar, secao_viga, material, apoio="engaste", origem=(0.0, 0.0, 0.0)):
    """Gerador de pórtico espacial: vãos ao longo de X e de Y e alturas dos pavimentos, em m."""
    x, y, z = origem
    return {"tipo": "gerar_portico_espacial", "vaosX": list(vaos_x), "vaosY": list(vaos_y), "alturas": list(alturas),
            "secaoPilar": secao_pilar, "secaoViga": secao_viga, "material": material, "apoio": apoio, "x": x, "y": y, "z": z}


def grelha(vaos_x, vaos_y, secao_viga, material, apoio="rotula", origem=(0.0, 0.0, 0.0)):
    """Gerador de grelha horizontal: vãos ao longo de X e de Y em m, no nível da origem; apoio em todo o contorno."""
    x, y, z = origem
    return {"tipo": "gerar_grelha", "vaosX": list(vaos_x), "vaosY": list(vaos_y), "secaoViga": secao_viga,
            "material": material, "apoio": apoio, "x": x, "y": y, "z": z}


def vento(v0, cpi, s1=1.0, categoria="II", classe=None, grupo_s3=2, direcoes=(0, 90, 180, 270), panos=None,
          edicao="NBR6123:2023", atrito=None, excentricidade=False):
    """Casos de vento da NBR 6123 sobre os panos de carga: um caso por direção e Cpi. A pressão sai do gerador do Reação."""
    op = {"tipo": "gerar_vento", "v0": v0, "cpi": list(cpi), "s1": s1, "categoria": categoria, "grupoS3": grupo_s3,
          "direcoes": list(direcoes), "edicao": edicao}
    if classe is not None:
        op["classe"] = classe
    if panos is not None:
        op["panos"] = list(panos)
    if atrito is not None:
        op["atrito"] = atrito
    if excentricidade:
        op["excentricidade"] = True
    return op


def imperfeicao(direcao, razao=333):
    """Imperfeição geométrica por desaprumo h/razao no cálculo: direcao "+X", "-X", "+Y", "-Y" ou "nenhuma"."""
    return {"tipo": "definir_imperfeicao", "direcao": direcao, "razao": razao}


def caso_sismico(nome, periodos=None, aceleracoes=None, espectro_de=None, fator_x=1.0, fator_y=1.0, fator_z=0.0,
                 direcoes="srss", amortecimento=0.05, ag_g=None, classe_terreno=None, categoria=1, sistema=None):
    """Caso sísmico por espectro de resposta. O espectro vem da NBR 15421 (ag_g, classe_terreno A a E, categoria 1 a 3
    e sistema da Tabela 6, como "portico-aco-usual"; escala I/R), do espectro de outro caso (espectro_de) ou de pontos
    (períodos em s, acelerações em m/s²)."""
    op = {"tipo": "acrescentar_caso_sismico", "nome": nome, "fatorX": fator_x, "fatorY": fator_y, "fatorZ": fator_z,
          "direcoes": direcoes, "amortecimento": amortecimento}
    if ag_g is not None:
        op.update({"agG": ag_g, "classeTerreno": classe_terreno, "categoria": categoria, "sistema": sistema})
    if espectro_de is not None:
        op["espectroDe"] = espectro_de
    if periodos is not None:
        op["periodos"] = list(periodos)
    if aceleracoes is not None:
        op["aceleracoes"] = list(aceleracoes)
    return op


def importar_csv(texto):
    """Proposta de importar um modelo em CSV (o formato de csv()) num modelo vazio; só entra se você aprovar na tela."""
    return {"tipo": "importar_csv", "csv": texto}


def placa(contorno, espessura, material, malha=0.5, elemento="laje"):
    """Laje ou parede (elemento "parede", num plano vertical) pelo contorno: cantos [x, y, z] em m, espessura e malha em m."""
    return {"tipo": "acrescentar_placa", "contorno": [list(p) for p in contorno], "espessura": espessura,
            "material": material, "malha": malha, "elemento": elemento}


def cor_caso(caso, cor=None):
    """Cor do caso de carga na tela, em #RRGGBB; None volta à cor automática."""
    return {"tipo": "cor_caso", "caso": caso, "cor": cor}


def ligacao(ligacao, no, apoio, apoiada, face="mesa", **pecas):
    """Ligação de aço no nó entre a barra que apoia e a apoiada: ligacao = "chapa_cisalhamento", "cantoneiras" ou
    "chapa_extremidade"; face = "mesa", "alma" ou "viga". As peças vão por nome, em m (f_w da solda em MPa):
    chapa={espessura, largura, altura, aco}, cantoneiras={abaViga, abaApoio, espessura, comprimento, aco},
    parafusos e parafusosApoio={diametro, material, linhas, colunas, espacamento, gabarito, borda, extremidade},
    solda, soldaMesas e soldaAlma={perna, comprimento, fw}."""
    op = {"tipo": "acrescentar_ligacao", "ligacao": ligacao, "no": no, "apoio": apoio, "apoiada": apoiada, "face": face}
    op.update(pecas)
    return op


def tipo_laje(laje, sistema, direcao=None, **dados):
    """Tipo da laje (formato 19): sistema = "macica", "nervurada", "trelicada", "vigota", "vigota_protendida",
    "alveolar", "steel_deck" ou "protendida"; direcao [x, y, z] nos tipos de uma direção. Os demais dados por nome,
    em m: entreEixo, larguraNervura, alturaTotal, capa, faixa, duasDirecoes, enchimento e produto (nomes do catálogo
    de lajes) e colaborante."""
    op = {"tipo": "tipo_laje", "laje": laje, "sistema": sistema}
    if direcao is not None:
        op["direcao"] = list(direcao)
    op.update(dados)
    return op


def agrupar_barras(nome, barras):
    """Grupo de barras (formato 29): ficam com as propriedades da primeira e mudar uma muda as outras."""
    return {"tipo": "agrupar_barras", "nome": nome, "barras": list(barras)}


def unir_peca(barras, nome=None):
    """Barras alinhadas em cadeia viram uma peça verificada como um elemento só (formato 29)."""
    op = {"tipo": "unir_peca", "barras": list(barras)}
    if nome is not None:
        op["nome"] = nome
    return op


def gerar_ligacoes(soldada=False, rigida=False, nos=None, emendas=False):
    """Ligações clássicas que faltam, pelo gerador da janela de Ligações (parafusada ou soldada, articulada ou rígida)."""
    op = {"tipo": "gerar_ligacoes", "soldada": soldada, "rigida": rigida, "emendas": emendas}
    if nos is not None:
        op["nos"] = list(nos)
    return op


def modelo_ligacao(modelo, ligacao=None, no=0, apoio=0, apoiada=0, face="mesa"):
    """Modelo pronto da biblioteca de Ligações pelo nome (troca a ligacao dada ou acrescenta no nó)."""
    op = {"tipo": "modelo_ligacao", "modelo": modelo, "no": no, "apoio": apoio, "apoiada": apoiada, "face": face}
    if ligacao is not None:
        op["ligacao"] = ligacao
    return op


def fundacao(elemento, pilares, a, b, altura, fck, **dados):
    """Fundação (formato 24): elemento = "sapata", "divisa", "associada" ou "bloco"; pilares = [{"no", "ap", "bp"}];
    medidas em m, fck em MPa. Os demais dados por nome: solo (kPa), cobrimento, rotacao (graus), deslocamento [x, y],
    noAlavanca, estacas [[x, y], ...], diametroEstaca, cargaEstaca (kN), aco, fundacao (número, para trocar)."""
    op = {"tipo": "fundacao", "elemento": elemento, "pilares": list(pilares), "a": a, "b": b, "altura": altura, "fck": fck}
    op.update(dados)
    return op


def criterio_madeira(barras, carregamento=None, umidade=None, colada=None):
    """Critérios da NBR 7190-1 nas barras de madeira: classe de carregamento 1 a 5, umidade 1 a 4 e colada (MLC)."""
    op = {"tipo": "criterio_madeira", "barras": list(barras)}
    for nome, valor in (("carregamento", carregamento), ("umidade", umidade), ("colada", colada)):
        if valor is not None:
            op[nome] = valor
    return op


def armadura(barra, inferior=None, superior=None, longitudinal=None, estribos=None):
    """Armadura adotada da barra de concreto (formato 26): barras {"quantidade", "diametro"} e estribos
    {"diametro", "espacamento", "ramos"}, em m. Sem nada, volta à escolha automática."""
    op = {"tipo": "armadura", "barra": barra}
    for nome, valor in (("inferior", inferior), ("superior", superior), ("longitudinal", longitudinal), ("estribos", estribos)):
        if valor is not None:
            op[nome] = valor
    return op
