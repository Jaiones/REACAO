namespace Reacao.OpenSees;

public static partial class OpenSeesExporter
{
    /// <summary>
    /// Maior número de equações da flambagem pela ponte: o OpenSees só devolve a matriz pelo sistema cheio (FullGeneral),
    /// que ele também fatora. No Tcl, que guarda a matriz em texto, o script para em 3000.
    /// </summary>
    public const int MaxBucklingEquations = 6000;

    /// <summary>Parte fixa do script Python: funções que rodam as análises e gravam o JSON de resultados.</summary>
    private const string PythonRuntime = """
GAUSS = [0.5 - math.sqrt(0.6) / 2.0, 0.5, 0.5 + math.sqrt(0.6) / 2.0]
PESOS = [5.0 / 18.0, 8.0 / 18.0, 5.0 / 18.0]


def _fixa(no, graus, soltos):
    graus = [0 if (no, k + 1) in soltos else g for k, g in enumerate(graus)]
    if any(graus):
        ops.fix(no, *graus)


def _massa_barra(massa, por_comprimento, aceita_consistente=True):
    if massa is None or not MASSA[massa][0] or por_comprimento == 0.0:
        return []
    return ['-mass', por_comprimento] + (['-cMass'] if MASSA[massa][1] and aceita_consistente else [])


def _massa_trelica(massa, por_comprimento):
    if massa is None or not MASSA[massa][0] or por_comprimento == 0.0:
        return []
    return ['-rho', por_comprimento, '-cMass', 1 if MASSA[massa][1] else 0]


def _vetor6(valores):
    valores = [float(v) for v in valores]
    return valores + [0.0] * (6 - len(valores))


def _preso(no, preso, deformada):
    # Força do nó preso levada ao nó do apoio, com o momento r x F do braço (na posição deformada em grandes deslocamentos).
    # Diafragma e igualdade de graus: (nó, graus ligados, tem braço), e só esses graus passam.
    preso, graus, braco = preso if isinstance(preso, tuple) else (preso, [1] * 6, True)
    f = [g * v for g, v in zip(graus, _vetor6(ops.nodeReaction(preso)))]
    if not braco:
        return f
    r = [b - a for a, b in zip(ops.nodeCoord(no), ops.nodeCoord(preso))]
    if deformada:
        r = [c + b - a for c, a, b in zip(r, ops.nodeDisp(no), ops.nodeDisp(preso))]
    momento = [r[1] * f[2] - r[2] * f[1], r[2] * f[0] - r[0] * f[2], r[0] * f[1] - r[1] * f[0]]
    return f[0:3] + [f[3 + i] + graus[3 + i] * momento[i] for i in range(3)]


def _ponta(forca, momento, eixos, trecho):
    # Esforços de uma ponta na convenção do Reação: força e momento que o nó aplica na barra (eixos globais, do
    # globalForce), levados do nó ao fim do trecho rígido e projetados nos eixos locais da barra indeformada.
    momento = [momento[0] - (trecho[1] * forca[2] - trecho[2] * forca[1]),
               momento[1] - (trecho[2] * forca[0] - trecho[0] * forca[2]),
               momento[2] - (trecho[0] * forca[1] - trecho[1] * forca[0])]
    return ([sum(eixos[i][k] * forca[k] for k in range(3)) for i in range(3)]
            + [sum(eixos[i][k] * momento[k] for k in range(3)) for i in range(3)])


def _finito(valores):
    return all(math.isfinite(v) for v in valores)


def _equilibrio(transformacao, carga, soltos):
    # Equilíbrio com a carga inteira. Devolve as barras de um só sentido frouxas; as dos pares com as duas frouxas ficam no ESTADO com
    # metade da rigidez nos dois sentidos, como no Reação, e o equilíbrio é refeito até o conjunto delas não mudar. Com pares, a primeira
    # volta é a do Reação, com todas ligadas: há casos com dois equilíbrios, um com o par pela metade e outro com uma só trabalhando.
    # A casca de base de um só sentido descola quando o deslocamento médio dos nós se afasta da base, a mesma regra do Reação.
    metade = None if PARES and UNILATERAIS else set()
    DESCOLADAS.clear()
    for _ in range(60):
        ESTADO.clear()
        ESTADO.update({b: 1.0 for b in UNILATERAIS} if metade is None else {b: 0.5 for b in metade})
        modelo(transformacao, None, soltos)
        ops.timeSeries('Linear', 1)
        ops.pattern('Plain', 1, 1)
        carga()
        ops.constraints(RESTRICOES)
        ops.numberer('RCM')
        ops.system('UmfPack')
        # Newton mesmo na análise linear: o elemento formulado em forças (ligação semirrígida) só leva a carga de barra
        # ao equilíbrio depois da primeira atualização de estado, e a barra de um só sentido é bilinear.
        ops.test('NormDispIncr', TOLERANCIA, 50)
        ops.algorithm('Newton')
        ops.integrator('LoadControl', 1.0)
        ops.analysis('Static')
        retorno = ops.analyze(1)
        if retorno != 0 and transformacao != 'Linear':
            # O Newton pode alternar entre dois estados das barras de um só sentido, e na casca a tangente do OpenSees não
            # tem a rigidez geométrica (convergência lenta). O KrylovNewton recomeça do estado sem carga.
            ops.algorithm('KrylovNewton')
            retorno = ops.analyze(1)
        if retorno != 0:
            raise RuntimeError('analyze devolveu %d (sistema singular ou sem convergência)' % retorno)
        normais = {b: sentido * float((ops.eleResponse(t, 'axialForce') or ops.eleResponse(t, 'basicForce'))[0]) for b, (t, sentido) in UNILATERAIS.items()}
        frouxas = {b for b, n in normais.items() if n <= 0}
        novas = {b for par in PARES if set(par) <= frouxas for b in par}
        longe = {c for c, (nos, normal) in BASES.items() if sum(ops.nodeDisp(n, g + 1) * normal[g] for n in nos for g in range(3)) > 0}
        if novas == metade and longe == DESCOLADAS:
            return frouxas
        metade = novas
        DESCOLADAS.clear()
        DESCOLADAS.update(longe)
    raise RuntimeError('o estado das barras ou da base de um só sentido ficou alternando')


def _estatica(indice, nome, segunda_ordem, carga, soltos):
    _equilibrio('PDelta' if segunda_ordem else 'Linear', carga, soltos)
    nos, reacoes, barras = _coleta(indice)
    return {'indice': indice, 'nome': nome, 'tipo': 'estatica', 'segunda_ordem': segunda_ordem, 'ok': True,
            'nos': nos, 'reacoes': reacoes, 'barras': barras, 'avisos': []}


def _engaste(indice, barra, fator):
    engaste = ENGASTAMENTO.get(indice, {}).get(str(barra))
    return engaste if engaste is None or fator is None else [fator * v for v in engaste]


def _coleta(indice, fator=None, deformada=False):
    # Deslocamentos, reações e esforços nas pontas do estado atual, nas convenções do Reação. fator: no histórico no
    # tempo, o valor da função da carga no instante, que multiplica as forças de engastamento; nele nenhuma barra fica
    # frouxa (análise linear).
    ops.reactions()
    nos = {str(n): _vetor6(ops.nodeDisp(t)) for n, (t, ndf) in NOS.items()}
    if not all(_finito(v) for v in nos.values()):
        raise RuntimeError('deslocamento não finito (estrutura instável ou mecanismo)')
    reacoes = {}
    for n, (t, fixos, terreno, presos, inclinado) in APOIOS.items():
        if inclinado is not None:
            continue
        soma = _vetor6(ops.nodeReaction(t))
        for p in presos:
            soma = [a + b for a, b in zip(soma, _preso(t, p, deformada))]
        soma = [r if f else 0.0 for r, f in zip(soma, fixos)]
        if terreno is not None:
            soma = [a + b for a, b in zip(soma, _vetor6(ops.nodeReaction(terreno)))]
        reacoes[str(n)] = soma
    inclinados = [(n, t, presos, e) for n, (t, fixos, terreno, presos, e) in APOIOS.items() if e is not None]
    if inclinados:
        # Apoio inclinado: tira os elementos de penalidade e calcula a reação pelo equilíbrio do nó.
        for n, t, presos, e in inclinados:
            ops.remove('element', e)
        ops.reactions()
        for n, t, presos, e in inclinados:
            soma = _vetor6(ops.nodeReaction(t))
            for p in presos:
                soma = [a + b for a, b in zip(soma, _preso(t, p, deformada))]
            reacoes[str(n)] = soma
    barras = {}
    for b, (t, tipo, eixos, inicio, fim) in BARRAS.items():
        if tipo == 'trelica':
            resposta = ops.eleResponse(t, 'axialForce')
            if resposta or eixos is None:
                # O cabo não tem essa resposta; o normal dele sai no _grandes.
                axial = float(resposta[0]) if resposta else 0.0
                barras[str(b)] = [-axial, 0.0, 0.0, 0.0, 0.0, 0.0, axial, 0.0, 0.0, 0.0, 0.0, 0.0]
            else:
                # Na 2ª ordem a barra de um só sentido é dispBeamColumn: forças das pontas com a cortante do P-Δ, como
                # no Reação; os momentos (da flexão desprezível) ficam nulos.
                g = [float(v) for v in ops.eleResponse(t, 'globalForce')]
                barras[str(b)] = (_ponta(g[0:3], [0.0, 0.0, 0.0], eixos, [0.0, 0.0, 0.0])[0:3] + [0.0, 0.0, 0.0]
                                  + _ponta(g[6:9], [0.0, 0.0, 0.0], eixos, [0.0, 0.0, 0.0])[0:3] + [0.0, 0.0, 0.0])
                axial = barras[str(b)][6]
            engaste = _engaste(indice, b, fator)
            # Barra frouxa (esforço nulo): como no Reação, a carga dela foi aos nós e a barra fica sem esforço.
            if engaste is not None and (fator is not None or axial != 0.0):
                barras[str(b)] = [a + c for a, c in zip(barras[str(b)], engaste)]
            elif engaste is not None:
                barras[str(b)] = [0.0] * 12  # na 2ª ordem sobra 1e-10 na transversal
        else:
            # Barra em cadeia (seção variável ou base elástica): início do primeiro elemento e fim do último. Na base
            # elástica, a mola concentrada no nó da ponta é parte da barra (a base do Reação está no esforço da ponta).
            t1, t2, m1, m2 = (t + (None, None))[:4] if isinstance(t, tuple) else (t, t, None, None)
            g = [float(v) for v in ops.eleResponse(t1, 'globalForce')]
            h = [float(v) for v in ops.eleResponse(t2, 'globalForce')]
            if m1 is not None:
                g = [a + b for a, b in zip(g[0:6], [float(v) for v in ops.eleResponse(m1, 'force')][6:12])] + g[6:12]
                h = h[0:6] + [a + b for a, b in zip(h[6:12], [float(v) for v in ops.eleResponse(m2, 'force')][6:12])]
            barras[str(b)] = _ponta(g[0:3], g[3:6], eixos, inicio) + _ponta(h[6:9], h[9:12], eixos, fim)
            engaste = _engaste(indice, b, fator)
            if engaste is not None:
                barras[str(b)] = [a + c for a, c in zip(barras[str(b)], engaste)]
    return nos, reacoes, barras


def _modal(indice, nome, modos, massas):
    modelo('Linear', indice, ())
    massas()
    ops.constraints('Transformation')
    ops.numberer('RCM')
    # SuperLU: aproveita a fatoração entre as iterações do Arnoldi (o padrão do OpenSees leva 11 vezes mais com 33 mil equações).
    ops.system('SparseGeneral')
    avisos = []
    try:
        autovalores = ops.eigen(modos)
    except Exception:
        autovalores = []
    if len(autovalores) != modos or not all(math.isfinite(v) and v > 0.0 for v in autovalores):
        avisos.append('solver_completo')
        autovalores = ops.eigen('-fullGenLapack', modos)
    if len(autovalores) != modos or not all(math.isfinite(v) and v > 0.0 for v in autovalores):
        raise RuntimeError('eigen não devolveu %d autovalores positivos: %r' % (modos, list(autovalores)))
    formas = [{str(n): _vetor6(ops.nodeEigenvector(t, k + 1)) for n, (t, ndf) in NOS.items()} for k in range(modos)]
    if not all(_finito(v) for forma in formas for v in forma.values()):
        raise RuntimeError('forma de modo não finita (estrutura instável ou sem massa suficiente)')
    return {'indice': indice, 'nome': nome, 'tipo': 'modal', 'ok': True,
            'autovalores': [float(v) for v in autovalores], 'modos': formas, 'avisos': avisos}


def _espectro(indice, nome, modos, massas, periodos, aceleracoes, escala, direcao):
    # Resposta máxima de cada modo pelo responseSpectrumAnalysis do OpenSees (φ·Γ·Sa/ω², com Γ do próprio OpenSees);
    # a combinação modal é feita no Reação, com as mesmas regras para os dois motores.
    resultado = _modal(indice, nome, modos, massas)
    ops.modalProperties()
    ops.timeSeries('Path', 1, '-time', *periodos, '-values', *aceleracoes, '-factor', escala)
    ops.system('UmfPack')
    ops.algorithm('Linear')
    ops.integrator('LoadControl', 0.0)
    ops.analysis('Static')
    respostas = []
    for k in range(modos):
        ops.responseSpectrumAnalysis(1, direcao, '-mode', k + 1)
        nos, reacoes, barras = _coleta(indice)
        if not all(_finito(v) for v in nos.values()):
            raise RuntimeError('resposta não finita no modo %d' % (k + 1))
        respostas.append({'nos': nos, 'reacoes': reacoes, 'barras': barras})
    return {'indice': indice, 'nome': nome, 'tipo': 'espectro', 'ok': True,
            'autovalores': resultado['autovalores'], 'respostas': respostas, 'avisos': resultado['avisos']}


def _grandes(indice, nome, passos, carga, soltos):
    # Grandes deslocamentos: transformação corrotacional nas barras e corotTruss nas treliças, Newton com a carga em
    # passos iguais, como o LargeDisplacementAnalysis do Reação. Nas barras só vai o esforço normal (tração positiva).
    modelo('Corotational', None, soltos)
    ops.timeSeries('Linear', 1)
    ops.pattern('Plain', 1, 1)
    carga()
    ops.constraints(RESTRICOES_PASSOS)
    ops.numberer('RCM')
    ops.system('UmfPack')
    ops.test('NormDispIncr', TOLERANCIA, 50)
    ops.algorithm('Newton')
    ops.integrator('LoadControl', 1.0 / passos)
    ops.analysis('Static')
    for _ in range(passos):
        retorno = ops.analyze(1)
        if retorno != 0:
            # A tangente da casca corrotacional não tem a rigidez geométrica: o passo é refeito com o KrylovNewton, e os seguintes também.
            ops.algorithm('KrylovNewton')
            retorno = ops.analyze(1)
        if retorno != 0:
            raise RuntimeError('analyze devolveu %d (sem convergência ou mecanismo)' % retorno)
    nos, reacoes, _ = _coleta(indice, deformada=True)
    if not all(_finito(v) for v in nos.values()):
        raise RuntimeError('deslocamento não finito')
    barras = {}
    for b, (t, tipo, eixos, inicio, fim) in BARRAS.items():
        if tipo == 'trelica':
            resposta = ops.eleResponse(t, 'axialForce')
            if resposta:
                normal = float(resposta[0])
            else:
                # Cabo (CatenaryCable): força da ponta mais tracionada, como no Reação.
                g = [float(v) for v in ops.eleResponse(t, 'globalForce')]
                normal = max(math.hypot(*g[0:3]), math.hypot(*g[3:6]))
        else:
            normal = float(ops.eleResponse(t[0] if isinstance(t, tuple) else t, 'basicForce')[0])
        barras[str(b)] = [-normal, 0.0, 0.0, 0.0, 0.0, 0.0, normal, 0.0, 0.0, 0.0, 0.0, 0.0]
    return {'indice': indice, 'nome': nome, 'tipo': 'grandes', 'ok': True,
            'nos': nos, 'reacoes': reacoes, 'barras': barras, 'avisos': []}


def _historico(indice, nome, massas, carga, soltos, funcao, base, direcao, passo, passos, alfa, beta):
    # Newmark com aceleração média constante (gamma = 1/2, beta = 1/4) e Rayleigh C = alfa·M + beta·K, como o
    # TimeHistoryAnalysis.RunDirect do Reação. Guarda o maior valor absoluto de cada grandeza ao longo do tempo.
    modelo('Linear', indice, soltos)
    massas()
    if base is not None:
        ops.timeSeries('Path', 2, '-time', *base[0], '-values', *base[1])
        ops.pattern('UniformExcitation', 2, direcao, '-accel', 2)
    if carga is not None:
        if funcao is None:
            ops.timeSeries('Constant', 1)
        else:
            ops.timeSeries('Path', 1, '-time', *funcao[0], '-values', *funcao[1])
        ops.pattern('Plain', 1, 1)
        carga()
    ops.constraints(RESTRICOES_PASSOS)
    ops.numberer('RCM')
    ops.system('UmfPack')
    ops.rayleigh(alfa, 0.0, beta, 0.0)
    ops.test('NormDispIncr', TOLERANCIA, 10)
    ops.algorithm('Linear')
    ops.integrator('Newmark', 0.5, 0.25)
    ops.analysis('Transient')
    picos = None
    for k in range(passos):
        retorno = ops.analyze(1, passo)
        if retorno != 0:
            raise RuntimeError('analyze devolveu %d no passo %d' % (retorno, k + 1))
        atual = _coleta(indice, 0.0 if carga is None else ops.getLoadFactor(1))
        if not all(_finito(v) for v in atual[0].values()):
            raise RuntimeError('deslocamento não finito no passo %d' % (k + 1))
        if picos is None:
            picos = [{c: [abs(x) for x in v] for c, v in t.items()} for t in atual]
        else:
            for p, t in zip(picos, atual):
                for c, v in t.items():
                    p[c] = [max(a, abs(x)) for a, x in zip(p[c], v)]
    return {'indice': indice, 'nome': nome, 'tipo': 'historico', 'ok': True,
            'nos': picos[0], 'reacoes': picos[1], 'barras': picos[2], 'avisos': []}


def _tirante(barra, rigidez, sentido, massa):
    # Rigidez à tração, amortecimento e rigidez à compressão da barra de um só sentido. Com estado (_equilibrio, _flambagem), a
    # fração da rigidez vale nos dois sentidos.
    if massa is not None:
        return rigidez, 0.0, rigidez
    if barra in ESTADO:
        return ESTADO[barra] * rigidez, 0.0, ESTADO[barra] * rigidez
    return (rigidez, 0.0, 0.0) if sentido > 0 else (0.0, 0.0, rigidez)


def _matriz(transformacao, carga, soltos, fator=1.0):
    # Matriz do sistema depois de um passo linear com o caso de carga vezes o fator: com fator 0 é K; com 1, K + Kg
    # dos esforços normais da análise de 1ª ordem (a rigidez do OpenSees é formada no estado atual). As duas vêm do
    # mesmo modelo, para os arredondamentos se cancelarem na diferença.
    modelo(transformacao, None, soltos)
    ops.timeSeries('Linear', 1)
    ops.pattern('Plain', 1, 1)
    carga()
    ops.constraints('Transformation')
    ops.numberer('RCM')
    ops.system('FullGeneral')
    ops.test('NormDispIncr', TOLERANCIA, 50)
    ops.algorithm('Linear')
    ops.integrator('LoadControl', fator)
    ops.analysis('Static')
    retorno = ops.analyze(1)
    if retorno != 0:
        raise RuntimeError('analyze devolveu %d (sistema singular ou mecanismo)' % retorno)
    a = ops.printA('-ret')
    n = int(round(math.sqrt(len(a))))
    if n * n != len(a) or n == 0:
        raise RuntimeError('printA devolveu %d valores, que não formam matriz quadrada' % len(a))
    if n > MAXIMO_EQUACOES:
        raise RuntimeError('%d equações: acima do limite de %d da flambagem pela ponte' % (n, MAXIMO_EQUACOES))
    # Só os termos não nulos: posição (linha * n + coluna) -> valor.
    return n, {p: float(v) for p, v in enumerate(a) if v != 0.0}


def _equacoes(no):
    # Equações de cada grau do nó, com o coeficiente; o nó de corpo rígido usa as do mestre: u = um + giro x braço.
    if no not in MESTRES:
        return [[(int(e), 1.0)] if e >= 0 else [] for e in ops.nodeDOFs(no)]
    mestre, x, y, z = MESTRES[no]
    m = [int(e) for e in ops.nodeDOFs(mestre)]
    graus = [[(0, 1.0), (4, z), (5, -y)], [(1, 1.0), (5, x), (3, -z)], [(2, 1.0), (3, y), (4, -x)], [(3, 1.0)], [(4, 1.0)], [(5, 1.0)]]
    return [[(m[g], c) for g, c in lista if m[g] >= 0 and c != 0.0] for lista in graus]


def _geometrica_cascas(n):
    # Rigidez geométrica das cascas, posição (linha * n + coluna) -> valor. A tangente do ASDShellQ4 -corotational (3.8) não a traz, mas a
    # força interna traz: ela sai por diferença central da força interna, com cada casca solta em nós próprios e todos os
    # graus impostos. O estado é só o de membrana da 1ª ordem (sem flexão nem rotação de corpo rígido), nos dois sinais:
    # a parte ímpar é a Kg linear nos esforços. Lê o modelo com a carga vezes 1, que fica montado depois do _matriz.
    kg = {}
    if not CASCAS:
        return kg
    equacoes, estado = [], []
    for nos, _, _, z, w, r in CASCAS:
        u = [[ops.nodeDisp(no, g) for g in range(1, 7)] for no in nos]
        giro = sum(w[i][k] * u[i][k] for i in range(4) for k in range(3))
        base = []
        for i in range(4):
            fora = sum(u[i][k] * z[k] for k in range(3))
            torce = sum(u[i][3 + k] * z[k] for k in range(3)) - giro
            base += [u[i][k] - fora * z[k] - giro * r[i][k] for k in range(3)] + [torce * z[k] for k in range(3)]
        estado.append(base)
        equacoes.append([lista for no in nos for lista in _equacoes(no)])
    ops.wipe()
    ops.model('basic', '-ndm', 3, '-ndf', 6)
    for e, (_, pontos, secao, _, _, _) in enumerate(CASCAS):
        for i, p in enumerate(pontos):
            ops.node(4 * e + i + 1, *p)
        ops.section('ElasticMembranePlateSection', e + 1, *secao)
        ops.element('ASDShellQ4', e + 1, 4 * e + 1, 4 * e + 2, 4 * e + 3, 4 * e + 4, e + 1, '-corotational')
    # O OpenSees não resolve um sistema sem graus livres: uma mola solta dá a única equação.
    a, b, ultimo = 4 * len(CASCAS) + 1, 4 * len(CASCAS) + 2, len(CASCAS) + 1
    ops.node(a, 0.0, 0.0, 0.0)
    ops.node(b, 0.0, 0.0, 0.0)
    ops.fix(a, 1, 1, 1, 1, 1, 1)
    ops.fix(b, 0, 1, 1, 1, 1, 1)
    ops.uniaxialMaterial('Elastic', 1, 1.0)
    ops.element('zeroLength', ultimo, a, b, '-mat', 1, '-dir', 1)
    ops.timeSeries('Constant', 1)
    ops.constraints('Transformation')
    ops.numberer('Plain')
    ops.system('BandGeneral')
    ops.algorithm('Linear')
    ops.integrator('LoadControl', 0.0)
    ops.analysis('Static')
    passo = 1e-5
    for j in range(24):
        for sinal, h in ((1, passo), (1, -passo), (-1, passo), (-1, -passo)):
            ops.pattern('Plain', 1, 1)
            for e, base in enumerate(estado):
                for g in range(24):
                    ops.sp(4 * e + g // 6 + 1, g % 6 + 1, sinal * base[g] + (h if g == j else 0.0))
            if ops.analyze(1) != 0:
                raise RuntimeError('rigidez geométrica das cascas: analyze falhou')
            ops.reactions()
            peso = sinal / (4 * h)
            for e, eq in enumerate(equacoes):
                if eq[j]:
                    for i in range(4):
                        for g, f in enumerate(ops.nodeReaction(4 * e + i + 1)):
                            for linha, a1 in eq[6 * i + g]:
                                for coluna, a2 in eq[j]:
                                    p = linha * n + coluna
                                    kg[p] = kg.get(p, 0.0) + a1 * a2 * peso * f
            ops.remove('loadPattern', 1)
    return kg


def _flambagem(indice, nome, modos, carga, soltos):
    # Rigidez do mesmo modelo ('PDeltaNL': transformação P-Delta e, nas barras contínuas, elemento com P-δ) com a carga
    # vezes 0, +1 e −1. A parte ímpar, (T(+1) − T(−1))/2, é a rigidez geométrica dos esforços normais da 1ª ordem; os
    # termos dos deslocamentos antes da flambagem, pares na carga, se cancelam, como na flambagem linear do Reação.
    if UNILATERAIS or BASES:
        # A barra que trabalha na 1ª ordem fica com a rigidez toda nos dois sentidos, e a frouxa sai.
        frouxas = _equilibrio('Linear', carga, soltos)
        for b in UNILATERAIS:
            ESTADO.setdefault(b, 0.0 if b in frouxas else 1.0)
    n, k = _matriz('PDeltaNL', carga, soltos, 0.0)
    p, menos = _matriz('PDeltaNL', carga, soltos, -1.0)
    m, mais = _matriz('PDeltaNL', carga, soltos, 1.0)
    if m != n or p != n:
        raise RuntimeError('as matrizes têm tamanhos diferentes (%d, %d e %d)' % (n, m, p))
    cascas = _geometrica_cascas(n)
    rigidez = [[p // n, p % n, v] for p, v in k.items()]
    geometrica = [[p // n, p % n, (mais.get(p, 0.0) - menos.get(p, 0.0)) / 2 + cascas.get(p, 0.0)] for p in sorted({*mais, *menos, *cascas})]
    geometrica = [termo for termo in geometrica if termo[2] != 0.0]
    if not _finito([v for _, _, v in rigidez]) or not _finito([v for _, _, v in geometrica]):
        raise RuntimeError('matriz com valor não finito')
    return {'indice': indice, 'nome': nome, 'tipo': 'flambagem', 'ok': True, 'modos': modos, 'n': n,
            'rigidez': rigidez, 'geometrica': geometrica, 'avisos': []}


def _versoes():
    try:
        from importlib.metadata import version
        pacote = version('openseespy')
    except Exception:
        pacote = None
    return {'opensees': str(ops.version()), 'openseespy': pacote, 'python': platform.python_version(), 'tcl': None}


def _executa():
    resultado = {'formato': 2, 'motor': _versoes(), 'analises': []}
    for indice, analise in enumerate(ANALISES):
        ESTADO.clear()
        DESCOLADAS.clear()
        try:
            resultado['analises'].append(analise())
        except Exception as erro:  # o erro de uma análise não derruba as outras
            resultado['analises'].append({'indice': indice, 'ok': False, 'erro': '%s: %s' % (type(erro).__name__, erro)})
    ops.wipe()
    with open(SAIDA, 'w', encoding='utf-8') as arquivo:
        json.dump(resultado, arquivo, allow_nan=False)

""" + "\nMAXIMO_EQUACOES = 6000\n";

    /// <summary>Parte fixa do script Tcl: os mesmos procedimentos do Python, com o JSON escrito à mão.</summary>
    private const string TclRuntime = """
set GAUSS(0) [expr {0.5 - sqrt(0.6) / 2.0}]
set GAUSS(1) 0.5
set GAUSS(2) [expr {0.5 + sqrt(0.6) / 2.0}]
set PESOS(0) [expr {5.0 / 18.0}]
set PESOS(1) [expr {8.0 / 18.0}]
set PESOS(2) [expr {5.0 / 18.0}]
set MAXIMO_EQUACOES 3000

proc fixa {no graus soltos} {
    set lista {}
    set algum 0
    set k 0
    foreach g $graus {
        incr k
        if {[lsearch -exact $soltos [list $no $k]] >= 0} { set g 0 }
        if {$g} { set algum 1 }
        lappend lista $g
    }
    if {$algum} { fix $no {*}$lista }
}

proc massa_barra {massa por_comprimento {aceita_consistente 1}} {
    global MASSA
    if {$massa < 0 || $por_comprimento == 0.0} { return {} }
    lassign [dict get $MASSA $massa] material consistente
    if {!$material} { return {} }
    set r [list -mass $por_comprimento]
    if {$consistente && $aceita_consistente} { lappend r -cMass }
    return $r
}

proc massa_trelica {massa por_comprimento} {
    global MASSA
    if {$massa < 0 || $por_comprimento == 0.0} { return {} }
    lassign [dict get $MASSA $massa] material consistente
    if {!$material} { return {} }
    return [list -rho $por_comprimento -cMass $consistente]
}

# Número em JSON com todos os algarismos; erro se não for finito.
proc numero {x} {
    if {[catch {expr {double($x)}} v] || $v != $v || abs($v) > 1.7976931348623157e308} {
        error "valor não finito (estrutura instável ou mecanismo)"
    }
    return [format %.17g $v]
}

proc lista_json {valores} {
    set r {}
    foreach v $valores { lappend r [numero $v] }
    return "\[[join $r ,]\]"
}

proc texto_json {s} {
    set s [string map [list \\ \\\\ \" \\\" \n \\n \r \\r \t \\t] $s]
    return "\"$s\""
}

proc soma6 {a b} {
    set r {}
    foreach x $a y $b { lappend r [expr {$x + $y}] }
    return $r
}

# Força do nó preso levada ao nó do apoio, com o momento r x F (ver o script Python).
proc preso {no outro deformada} {
    lassign $outro outro graus braco
    if {$graus eq ""} { set graus {1 1 1 1 1 1}; set braco 1 }
    set f {}
    foreach g $graus v [vetor6 [nodeReaction $outro]] { lappend f [expr {$g * $v}] }
    if {!$braco} { return $f }
    set r {}
    foreach a [nodeCoord $no] b [nodeCoord $outro] { lappend r [expr {$b - $a}] }
    if {$deformada} {
        set novo {}
        foreach c $r a [lrange [nodeDisp $no] 0 2] b [lrange [nodeDisp $outro] 0 2] { lappend novo [expr {$c + $b - $a}] }
        set r $novo
    }
    lassign $f fx fy fz mx my mz
    lassign $r rx ry rz
    lassign $graus g1 g2 g3 g4 g5 g6
    return [list $fx $fy $fz [expr {$mx + $g4*($ry*$fz - $rz*$fy)}] [expr {$my + $g5*($rz*$fx - $rx*$fz)}] [expr {$mz + $g6*($rx*$fy - $ry*$fx)}]]
}

proc vetor6 {valores} {
    while {[llength $valores] < 6} { lappend valores 0.0 }
    return $valores
}

# Esforços de uma ponta na convenção do Reação (ver o script Python).
proc ponta {forca momento eixos trecho} {
    lassign $forca fx fy fz
    lassign $momento mx my mz
    lassign $trecho dx dy dz
    set m [list [expr {$mx - ($dy * $fz - $dz * $fy)}] [expr {$my - ($dz * $fx - $dx * $fz)}] [expr {$mz - ($dx * $fy - $dy * $fx)}]]
    set r {}
    foreach v [list $forca $m] {
        foreach linha $eixos {
            set s 0.0
            foreach e $linha c $v { set s [expr {$s + $e * $c}] }
            lappend r $s
        }
    }
    return $r
}

proc positivos {valores quantos} {
    if {[llength $valores] != $quantos} { return 0 }
    foreach v $valores {
        if {[catch {expr {double($v)}} d] || $d != $d || $d <= 0.0 || $d > 1.7976931348623157e308} { return 0 }
    }
    return 1
}

# Tabela {número -> valores} em JSON.
proc tabela_json {tabela} {
    set r {}
    dict for {n v} $tabela { lappend r "\"$n\": [lista_json $v]" }
    return "{[join $r ,]}"
}

# Forças de engastamento da barra, vezes o fator da carga no histórico no tempo (vazio = estática).
proc engaste {indice barra fator} {
    global ENGASTAMENTO
    set r {}
    foreach v [dict get $ENGASTAMENTO $indice $barra] { lappend r [expr {$fator eq "" ? $v : $fator * $v}] }
    return $r
}

# Deslocamentos, reações e esforços nas pontas do estado atual, nas convenções do Reação (ver o script Python).
proc coleta {indice {fator ""} {deformada 0}} {
    global NOS APOIOS BARRAS ENGASTAMENTO
    reactions
    set nos {}
    dict for {n info} $NOS {
        lassign $info t ndf
        set v [vetor6 [nodeDisp $t]]
        foreach x $v { numero $x }
        dict set nos $n $v
    }
    set reacoes {}
    set inclinados {}
    dict for {n info} $APOIOS {
        lassign $info t fixos terreno presos inclinado
        if {$inclinado >= 0} { lappend inclinados [list $n $t $presos $inclinado]; continue }
        set soma [vetor6 [nodeReaction $t]]
        foreach p $presos { set soma [soma6 $soma [preso $t $p $deformada]] }
        set fixado {}
        foreach r $soma f $fixos { lappend fixado [expr {$f ? $r : 0.0}] }
        set soma $fixado
        if {$terreno >= 0} { set soma [soma6 $soma [vetor6 [nodeReaction $terreno]]] }
        dict set reacoes $n $soma
    }
    if {[llength $inclinados] > 0} {
        foreach i $inclinados { remove element [lindex $i 3] }
        reactions
        foreach i $inclinados {
            lassign $i n t presos e
            set soma [vetor6 [nodeReaction $t]]
            foreach p $presos { set soma [soma6 $soma [preso $t $p $deformada]] }
            dict set reacoes $n $soma
        }
    }
    set barras {}
    dict for {b info} $BARRAS {
        lassign $info t tipo eixos inicio fim
        if {$tipo eq "trelica"} {
            set resposta [eleResponse $t axialForce]
            if {[llength $resposta] > 0 || [llength $eixos] == 0} {
                # O cabo não tem essa resposta; o normal dele sai no grandes.
                set axial [expr {[llength $resposta] > 0 ? [lindex $resposta 0] : 0.0}]
                set v [list [expr {-$axial}] 0.0 0.0 0.0 0.0 0.0 $axial 0.0 0.0 0.0 0.0 0.0]
            } else {
                # Na 2ª ordem a barra de um só sentido é dispBeamColumn: forças das pontas com a cortante do P-Δ.
                set g [eleResponse $t globalForce]
                set v [concat [lrange [ponta [lrange $g 0 2] {0.0 0.0 0.0} $eixos {0.0 0.0 0.0}] 0 2] {0.0 0.0 0.0} [lrange [ponta [lrange $g 6 8] {0.0 0.0 0.0} $eixos {0.0 0.0 0.0}] 0 2] {0.0 0.0 0.0}]
                set axial [lindex $v 6]
            }
            if {[dict exists $ENGASTAMENTO $indice $b]} {
                if {$fator ne "" || $axial != 0.0} {
                    set e [engaste $indice $b $fator]
                    set v [concat [soma6 [lrange $v 0 5] [lrange $e 0 5]] [soma6 [lrange $v 6 11] [lrange $e 6 11]]]
                } else {
                    set v [lrepeat 12 0.0]
                }
            }
        } else {
            # Barra em cadeia (seção variável ou base elástica): ver o script Python.
            lassign $t t1 t2 m1 m2
            if {$t2 eq ""} {set t2 $t1}
            set g [eleResponse $t1 globalForce]
            set h [eleResponse $t2 globalForce]
            if {$m1 ne ""} {
                set g [concat [soma6 [lrange $g 0 5] [lrange [eleResponse $m1 force] 6 11]] [lrange $g 6 11]]
                set h [concat [lrange $h 0 5] [soma6 [lrange $h 6 11] [lrange [eleResponse $m2 force] 6 11]]]
            }
            set v [concat [ponta [lrange $g 0 2] [lrange $g 3 5] $eixos $inicio] [ponta [lrange $h 6 8] [lrange $h 9 11] $eixos $fim]]
            if {[dict exists $ENGASTAMENTO $indice $b]} {
                set e [engaste $indice $b $fator]
                set v [concat [soma6 [lrange $v 0 5] [lrange $e 0 5]] [soma6 [lrange $v 6 11] [lrange $e 6 11]]]
            }
        }
        dict set barras $b $v
    }
    return [list $nos $reacoes $barras]
}

# Equilíbrio com a carga inteira; devolve as barras de um só sentido frouxas (ver _equilibrio no script Python).
proc equilibrio {transformacao carga soltos} {
    global TOLERANCIA RESTRICOES ESTADO UNILATERAIS PARES BASES DESCOLADAS
    set DESCOLADAS {}
    set metade [expr {[llength $PARES] && [dict size $UNILATERAIS] ? "todas" : ""}]
    for {set volta 0} {$volta < 60} {incr volta} {
        set ESTADO [dict create]
        if {$metade eq "todas"} {
            foreach b [dict keys $UNILATERAIS] { dict set ESTADO $b 1.0 }
        } else {
            foreach b $metade { dict set ESTADO $b 0.5 }
        }
        modelo $transformacao -1 $soltos
        timeSeries Linear 1
        pattern Plain 1 1 [list $carga]
        constraints $RESTRICOES
        numberer RCM
        system UmfPack
        test NormDispIncr $TOLERANCIA 50
        algorithm Newton
        integrator LoadControl 1.0
        analysis Static
        set retorno [analyze 1]
        if {$retorno != 0 && $transformacao ne "Linear"} {
            # Ver o script Python: barras de um só sentido alternando de estado, ou casca com convergência lenta.
            algorithm KrylovNewton
            set retorno [analyze 1]
        }
        if {$retorno != 0} { error "analyze devolveu $retorno (sistema singular ou sem convergência)" }
        set frouxas {}
        dict for {b dados} $UNILATERAIS {
            lassign $dados t sentido
            set n [eleResponse $t axialForce]
            if {[llength $n] == 0} { set n [eleResponse $t basicForce] }
            if {$sentido * [lindex $n 0] <= 0} { lappend frouxas $b }
        }
        set novas {}
        foreach par $PARES {
            lassign $par a b
            if {$a in $frouxas && $b in $frouxas} { lappend novas $a $b }
        }
        set novas [lsort -integer -unique $novas]
        set longe {}
        dict for {c dados} $BASES {
            lassign $dados nos normal
            set w 0.0
            foreach n $nos { foreach g {1 2 3} z $normal { set w [expr {$w + [nodeDisp $n $g] * $z}] } }
            if {$w > 0} { lappend longe $c }
        }
        if {$novas eq $metade && $longe eq $DESCOLADAS} { return $frouxas }
        set metade $novas
        set DESCOLADAS $longe
    }
    error "o estado das barras ou da base de um só sentido ficou alternando"
}

proc estatica {indice nome segunda_ordem carga soltos} {
    equilibrio [expr {$segunda_ordem ? "PDelta" : "Linear"}] $carga $soltos
    lassign [coleta $indice] nos reacoes barras
    return "{\"indice\": $indice, \"nome\": [texto_json $nome], \"tipo\": \"estatica\", \"segunda_ordem\": [expr {$segunda_ordem ? "true" : "false"}], \"ok\": true, \"nos\": [tabela_json $nos], \"reacoes\": [tabela_json $reacoes], \"barras\": [tabela_json $barras], \"avisos\": \[\]}"
}

# Autovalores do modelo com as massas da análise e os avisos; as formas ficam no OpenSees.
proc autovalores {indice modos massas} {
    modelo Linear $indice {}
    $massas
    constraints Transformation
    numberer RCM
    system SparseGeneral
    set avisos {}
    if {[catch {eigen $modos} autovalores] || ![positivos $autovalores $modos]} {
        lappend avisos "\"solver_completo\""
        set autovalores [eigen -fullGenLapack $modos]
    }
    if {![positivos $autovalores $modos]} { error "eigen não devolveu $modos autovalores positivos: $autovalores" }
    return [list $autovalores $avisos]
}

proc modal {indice nome modos massas} {
    global NOS
    lassign [autovalores $indice $modos $massas] autovalores avisos
    set formas {}
    for {set k 1} {$k <= $modos} {incr k} {
        set forma {}
        dict for {n info} $NOS {
            lassign $info t ndf
            lappend forma "\"$n\": [lista_json [vetor6 [nodeEigenvector $t $k]]]"
        }
        lappend formas "{[join $forma ,]}"
    }
    return "{\"indice\": $indice, \"nome\": [texto_json $nome], \"tipo\": \"modal\", \"ok\": true, \"autovalores\": [lista_json $autovalores], \"modos\": \[[join $formas ,]\], \"avisos\": \[[join $avisos ,]\]}"
}

# Resposta máxima de cada modo pelo responseSpectrumAnalysis (ver o script Python).
proc espectro {indice nome modos massas periodos aceleracoes escala direcao} {
    lassign [autovalores $indice $modos $massas] autovalores avisos
    modalProperties
    timeSeries Path 1 -time $periodos -values $aceleracoes -factor $escala
    system UmfPack
    algorithm Linear
    integrator LoadControl 0.0
    analysis Static
    set respostas {}
    for {set k 1} {$k <= $modos} {incr k} {
        responseSpectrumAnalysis 1 $direcao -mode $k
        lassign [coleta $indice] nos reacoes barras
        lappend respostas "{\"nos\": [tabela_json $nos], \"reacoes\": [tabela_json $reacoes], \"barras\": [tabela_json $barras]}"
    }
    return "{\"indice\": $indice, \"nome\": [texto_json $nome], \"tipo\": \"espectro\", \"ok\": true, \"autovalores\": [lista_json $autovalores], \"respostas\": \[[join $respostas ,]\], \"avisos\": \[[join $avisos ,]\]}"
}

# Grandes deslocamentos: Newton com a carga em passos iguais (ver o script Python).
proc grandes {indice nome passos carga soltos} {
    global BARRAS TOLERANCIA RESTRICOES_PASSOS
    modelo Corotational -1 $soltos
    timeSeries Linear 1
    pattern Plain 1 1 [list $carga]
    constraints $RESTRICOES_PASSOS
    numberer RCM
    system UmfPack
    test NormDispIncr $TOLERANCIA 50
    algorithm Newton
    integrator LoadControl [expr {1.0 / $passos}]
    analysis Static
    for {set k 0} {$k < $passos} {incr k} {
        set retorno [analyze 1]
        if {$retorno != 0} {
            # Ver o script Python: tangente da casca sem a rigidez geométrica.
            algorithm KrylovNewton
            set retorno [analyze 1]
        }
        if {$retorno != 0} { error "analyze devolveu $retorno (sem convergência ou mecanismo)" }
    }
    lassign [coleta $indice "" 1] nos reacoes
    set barras {}
    dict for {b info} $BARRAS {
        lassign $info t tipo
        if {$tipo eq "trelica"} {
            set normal [lindex [eleResponse $t axialForce] 0]
            if {$normal eq ""} {
                # Cabo (CatenaryCable): força da ponta mais tracionada, como no Reação.
                lassign [eleResponse $t globalForce] x1 y1 z1 x2 y2 z2
                set normal [expr {max(sqrt($x1*$x1 + $y1*$y1 + $z1*$z1), sqrt($x2*$x2 + $y2*$y2 + $z2*$z2))}]
            }
        } else {
            set normal [lindex [eleResponse [lindex $t 0] basicForce] 0]
        }
        dict set barras $b [list [expr {-$normal}] 0.0 0.0 0.0 0.0 0.0 $normal 0.0 0.0 0.0 0.0 0.0]
    }
    return "{\"indice\": $indice, \"nome\": [texto_json $nome], \"tipo\": \"grandes\", \"ok\": true, \"nos\": [tabela_json $nos], \"reacoes\": [tabela_json $reacoes], \"barras\": [tabela_json $barras], \"avisos\": \[\]}"
}

# Newmark com Rayleigh, guardando os picos (ver o script Python). carga, funcao e base vazias = não há.
proc historico {indice nome massas carga soltos funcao base direcao passo passos alfa beta} {
    global TOLERANCIA RESTRICOES_PASSOS
    modelo Linear $indice $soltos
    $massas
    if {[llength $base] > 0} {
        timeSeries Path 2 -time [lindex $base 0] -values [lindex $base 1]
        pattern UniformExcitation 2 $direcao -accel 2
    }
    if {$carga ne ""} {
        if {[llength $funcao] == 0} {
            timeSeries Constant 1
        } else {
            timeSeries Path 1 -time [lindex $funcao 0] -values [lindex $funcao 1]
        }
        pattern Plain 1 1 [list $carga]
    }
    constraints $RESTRICOES_PASSOS
    numberer RCM
    system UmfPack
    rayleigh $alfa 0.0 $beta 0.0
    test NormDispIncr $TOLERANCIA 10
    algorithm Linear
    integrator Newmark 0.5 0.25
    analysis Transient
    set picos [list {} {} {}]
    for {set k 1} {$k <= $passos} {incr k} {
        set retorno [analyze 1 $passo]
        if {$retorno != 0} { error "analyze devolveu $retorno no passo $k" }
        set novos {}
        foreach antes $picos atual [coleta $indice [expr {$carga eq "" ? 0.0 : [getLoadFactor 1]}]] {
            dict for {n v} $atual {
                set maiores {}
                foreach x $v y [expr {[dict exists $antes $n] ? [dict get $antes $n] : {}}] {
                    set x [expr {abs($x)}]
                    lappend maiores [expr {$y ne "" && $y > $x ? $y : $x}]
                }
                dict set antes $n $maiores
            }
            lappend novos $antes
        }
        set picos $novos
    }
    lassign $picos nos reacoes barras
    return "{\"indice\": $indice, \"nome\": [texto_json $nome], \"tipo\": \"historico\", \"ok\": true, \"nos\": [tabela_json $nos], \"reacoes\": [tabela_json $reacoes], \"barras\": [tabela_json $barras], \"avisos\": \[\]}"
}

# Rigidez da barra de um só sentido (ver _tirante no script Python).
proc tirante {barra rigidez sentido massa} {
    global ESTADO
    if {$massa >= 0} { return [list $rigidez 0.0 $rigidez] }
    if {[dict exists $ESTADO $barra]} {
        set k [expr {[dict get $ESTADO $barra] * $rigidez}]
        return [list $k 0.0 $k]
    }
    return [expr {$sentido > 0 ? [list $rigidez 0.0 0.0] : [list 0.0 0.0 $rigidez]}]
}

# Matriz do sistema depois de um passo linear (ver o script Python). Pede a matriz com -ret (10 decimais no OpenSees.exe 3.8);
# se o OpenSees não tiver a opção, lê o arquivo do -file, que pode vir com menos algarismos.
proc matriz {transformacao carga soltos {fator 1.0}} {
    global TOLERANCIA MAXIMO_EQUACOES SAIDA PRECISAO_REDUZIDA
    modelo $transformacao -1 $soltos
    timeSeries Linear 1
    pattern Plain 1 1 [list $carga]
    constraints Transformation
    numberer RCM
    system FullGeneral
    test NormDispIncr $TOLERANCIA 50
    algorithm Linear
    integrator LoadControl $fator
    analysis Static
    set retorno [analyze 1]
    if {$retorno != 0} { error "analyze devolveu $retorno (sistema singular ou mecanismo)" }
    if {[catch {printA -ret} a] || [llength $a] == 0} {
        set arquivo "$SAIDA.matriz.txt"
        printA -file $arquivo
        set canal [open $arquivo r]
        set a [regexp -all -inline {[-+0-9.eEinfINFnaN]+} [read $canal]]
        close $canal
        file delete $arquivo
        set PRECISAO_REDUZIDA 1
    }
    set n [expr {int(round(sqrt([llength $a])))}]
    if {$n * $n != [llength $a] || $n == 0} { error "printA devolveu [llength $a] valores, que não formam matriz quadrada" }
    if {$n > $MAXIMO_EQUACOES} { error "$n equações: acima do limite de $MAXIMO_EQUACOES da flambagem pela ponte" }
    return [list $n $a]
}

# Equações e coeficientes de cada grau do nó (ver _equacoes no script Python).
proc equacoes_no {no} {
    global MESTRES
    if {![dict exists $MESTRES $no]} {
        set lista {}
        foreach e [nodeDOFs $no] { lappend lista [expr {$e >= 0 ? [list [int_de $e] 1.0] : {}}] }
        return $lista
    }
    lassign [dict get $MESTRES $no] mestre x y z
    set m {}
    foreach e [nodeDOFs $mestre] { lappend m [int_de $e] }
    set lista {}
    foreach graus [list [list 0 1.0 4 $z 5 [expr {-$y}]] [list 1 1.0 5 $x 3 [expr {-$z}]] [list 2 1.0 3 $y 4 [expr {-$x}]] {3 1.0} {4 1.0} {5 1.0}] {
        set linha {}
        foreach {g c} $graus { if {[lindex $m $g] >= 0 && $c != 0.0} { lappend linha [lindex $m $g] $c } }
        lappend lista $linha
    }
    return $lista
}

proc int_de {e} { return [expr {int($e)}] }

# Rigidez geométrica das cascas por diferença central da força interna (ver _geometrica_cascas no script Python).
# Devolve um dicionário posição (linha·n + coluna) -> valor.
proc geometrica_cascas {n} {
    global CASCAS
    set kg [dict create]
    if {[llength $CASCAS] == 0} { return $kg }
    set equacoes {}
    set estado {}
    foreach casca $CASCAS {
        lassign $casca nos pontos secao z w r
        set u {}
        set eq {}
        foreach no $nos {
            set d {}
            for {set g 1} {$g <= 6} {incr g} { lappend d [nodeDisp $no $g] }
            lappend u $d
            lappend eq {*}[equacoes_no $no]
        }
        set giro 0.0
        foreach d $u v $w { foreach k {0 1 2} { set giro [expr {$giro + [lindex $v $k] * [lindex $d $k]}] } }
        set base {}
        foreach d $u v $r {
            set fora 0.0
            set torce [expr {-$giro}]
            foreach k {0 1 2} {
                set fora [expr {$fora + [lindex $d $k] * [lindex $z $k]}]
                set torce [expr {$torce + [lindex $d [expr {3 + $k}]] * [lindex $z $k]}]
            }
            foreach k {0 1 2} { lappend base [expr {[lindex $d $k] - $fora * [lindex $z $k] - $giro * [lindex $v $k]}] }
            foreach k {0 1 2} { lappend base [expr {$torce * [lindex $z $k]}] }
        }
        lappend estado $base
        lappend equacoes $eq
    }
    wipe
    model basic -ndm 3 -ndf 6
    set e 0
    foreach casca $CASCAS {
        lassign $casca nos pontos secao
        set i 0
        foreach p $pontos { incr i; node [expr {4 * $e + $i}] {*}$p }
        set a [expr {4 * $e}]
        incr e
        section ElasticMembranePlateSection $e {*}$secao
        element ASDShellQ4 $e [expr {$a + 1}] [expr {$a + 2}] [expr {$a + 3}] [expr {$a + 4}] $e -corotational
    }
    # O OpenSees não resolve um sistema sem graus livres: uma mola solta dá a única equação.
    set a [expr {4 * $e + 1}]
    set b [expr {4 * $e + 2}]
    node $a 0.0 0.0 0.0
    node $b 0.0 0.0 0.0
    fix $a 1 1 1 1 1 1
    fix $b 0 1 1 1 1 1
    uniaxialMaterial Elastic 1 1.0
    element zeroLength [expr {$e + 1}] $a $b -mat 1 -dir 1
    timeSeries Constant 1
    constraints Transformation
    numberer Plain
    system BandGeneral
    algorithm Linear
    integrator LoadControl 0.0
    analysis Static
    for {set j 0} {$j < 24} {incr j} {
        foreach {sinal h} {1 1e-5 1 -1e-5 -1 1e-5 -1 -1e-5} {
            set impostos {}
            set e 0
            foreach base $estado {
                for {set g 0} {$g < 24} {incr g} {
                    append impostos "sp [expr {4 * $e + $g / 6 + 1}] [expr {$g % 6 + 1}] [expr {$sinal * [lindex $base $g] + ($g == $j ? $h : 0.0)}]\n"
                }
                incr e
            }
            pattern Plain 1 1 $impostos
            if {[analyze 1] != 0} { error "rigidez geométrica das cascas: analyze falhou" }
            reactions
            set peso [expr {$sinal / (4 * $h)}]
            set e 0
            foreach eq $equacoes {
                if {[llength [lindex $eq $j]] > 0} {
                    for {set g 0} {$g < 24} {incr g} {
                        if {[llength [lindex $eq $g]] == 0} { continue }
                        set f [expr {$peso * [nodeReaction [expr {4 * $e + $g / 6 + 1}] [expr {$g % 6 + 1}]]}]
                        foreach {linha a1} [lindex $eq $g] { foreach {coluna a2} [lindex $eq $j] {
                            set posicao [expr {$linha * $n + $coluna}]
                            set valor [expr {$a1 * $a2 * $f}]
                            if {[dict exists $kg $posicao]} { set valor [expr {$valor + [dict get $kg $posicao]}] }
                            dict set kg $posicao $valor
                        } }
                    }
                }
                incr e
            }
            remove loadPattern 1
        }
    }
    return $kg
}

proc flambagem {indice nome modos carga soltos} {
    global PRECISAO_REDUZIDA ESTADO UNILATERAIS BASES
    set PRECISAO_REDUZIDA 0
    if {[dict size $UNILATERAIS] > 0 || [dict size $BASES] > 0} {
        set frouxas [equilibrio Linear $carga $soltos]
        foreach b [dict keys $UNILATERAIS] { if {![dict exists $ESTADO $b]} { dict set ESTADO $b [expr {$b in $frouxas ? 0.0 : 1.0}] } }
    }
    lassign [matriz PDeltaNL $carga $soltos 0.0] n k
    if {$PRECISAO_REDUZIDA} {
        # Sem printA -ret a matriz vem do arquivo, com poucos algarismos: a diferença K + Kg − K só se salva com o mesmo
        # elemento nas duas matrizes. Volta à Kg só da corda (PDeltaCorda: elasticBeamColumn com a transformação PDelta).
        lassign [matriz Linear $carga $soltos] n k
        lassign [matriz PDeltaCorda $carga $soltos] m t
    } else {
        # Parte ímpar na carga: (T(+1) − T(−1))/2, sem os termos dos deslocamentos antes da flambagem (ver o Python).
        lassign [matriz PDeltaNL $carga $soltos -1.0] p menos
        lassign [matriz PDeltaNL $carga $soltos 1.0] m mais
        if {$p != $n} { error "as matrizes têm tamanhos diferentes ($n e $p)" }
        set t {}
        foreach a $k b $mais c $menos { lappend t [expr {$a + ($b - $c) / 2.0}] }
    }
    if {$m != $n} { error "as duas matrizes têm tamanhos diferentes ($n e $m)" }
    dict for {posicao valor} [geometrica_cascas $n] { lset t $posicao [expr {[lindex $t $posicao] + $valor}] }
    set rigidez {}
    set geometrica {}
    set p 0
    for {set i 0} {$i < $n} {incr i} {
        for {set j 0} {$j < $n} {incr j} {
            set a [lindex $k $p]
            set b [lindex $t $p]
            if {$a != 0.0} { lappend rigidez "\[$i,$j,[numero $a]\]" }
            if {$b != $a} { lappend geometrica "\[$i,$j,[numero [expr {$b - $a}]]\]" }
            incr p
        }
    }
    set avisos [expr {$PRECISAO_REDUZIDA ? "\"matriz_precisao_reduzida\"" : ""}]
    return "{\"indice\": $indice, \"nome\": [texto_json $nome], \"tipo\": \"flambagem\", \"ok\": true, \"modos\": $modos, \"n\": $n, \"rigidez\": \[[join $rigidez ,]\], \"geometrica\": \[[join $geometrica ,]\], \"avisos\": \[$avisos\]}"
}

proc versoes {} {
    if {[catch {version} v]} { set v "desconhecida" }
    return "{\"opensees\": [texto_json [string trim $v]], \"openseespy\": null, \"python\": null, \"tcl\": [texto_json [info patchlevel]]}"
}

proc executa {} {
    global ANALISES SAIDA
    set resultados {}
    set indice 0
    foreach analise $ANALISES {
        set ::ESTADO [dict create]
        set ::DESCOLADAS {}
        if {[catch {{*}$analise} r]} {
            lappend resultados "{\"indice\": $indice, \"ok\": false, \"erro\": [texto_json $r]}"
        } else {
            lappend resultados $r
        }
        incr indice
    }
    catch {wipe}
    set canal [open $SAIDA w]
    fconfigure $canal -encoding utf-8
    puts $canal "{\"formato\": 2, \"motor\": [versoes], \"analises\": \[[join $resultados ,]\]}"
    close $canal
}

""";
}
