# -*- coding: utf-8 -*-
"""Executável do OpenSees (Tcl) simulado, para testar os scripts Tcl da ponte sem o OpenSees.exe.

Interpretador Tcl de verdade (o do tkinter) com os comandos do OpenSees ligados às funções do OpenSeesPy, que é o
mesmo núcleo do executável. Uso: python opensees_tcl.py script.tcl [argumentos...]. Com REACAO_TCL_SEM_RET=1, o
printA não aceita -ret e grava o arquivo do -file com 6 algarismos, como o executável que não tem a opção.

Não contém código do OpenSees: só chama o OpenSeesPy instalado na máquina.
"""
import os
import sys
import tkinter

import openseespy.opensees as ops

tcl = tkinter.Tcl()


def _valor(texto):
    try:
        return int(texto)
    except ValueError:
        try:
            return float(texto)
        except ValueError:
            return texto


def _tcl(resultado):
    if resultado is None:
        return ''
    if isinstance(resultado, (list, tuple)):
        return ' '.join(repr(float(v)) if isinstance(v, float) else str(v) for v in resultado)
    return repr(resultado) if isinstance(resultado, float) else str(resultado)


def _comando(nome):
    funcao = getattr(ops, nome)

    def chama(*args):
        return _tcl(funcao(*[_valor(a) for a in args]))
    return chama


def _timeSeries(*args):
    # No Tcl os pontos de -time e -values vêm numa lista só; no OpenSeesPy, um argumento por ponto.
    valores = []
    for anterior, a in zip(('',) + args, args):
        valores += [float(v) for v in tcl.splitlist(a)] if anterior in ('-time', '-values') else [_valor(a)]
    ops.timeSeries(*valores)
    return ''


def _pattern(*args):
    if args[0] == 'UniformExcitation':
        ops.pattern(*[_valor(a) for a in args])
        return ''
    corpo = args[-1]
    ops.pattern(*[_valor(a) for a in args[:-1]])
    tcl.eval(corpo)
    return ''


def _printA(*args):
    sem_ret = os.environ.get('REACAO_TCL_SEM_RET') == '1'
    a = ops.printA('-ret')
    if '-ret' in args:
        if sem_ret:
            raise RuntimeError('printA: opção -ret desconhecida')
        return _tcl(a)
    if '-file' in args:
        caminho = args[list(args).index('-file') + 1]
        n = int(round(len(a) ** 0.5))
        with open(caminho, 'w') as arquivo:
            for i in range(n):
                arquivo.write(' '.join('%g' % v for v in a[i * n:(i + 1) * n]) + ' \n')
    return ''


def _version(*args):
    return str(ops.version())


COMANDOS = ['wipe', 'model', 'node', 'fix', 'equalDOF', 'rigidDiaphragm', 'rigidLink', 'uniaxialMaterial', 'element',
            'geomTransf', 'section', 'beamIntegration', 'nDMaterial', 'load', 'eleLoad', 'sp', 'mass',
            'constraints', 'numberer', 'system', 'test', 'algorithm', 'integrator', 'analysis', 'analyze', 'reactions',
            'nodeCoord', 'nodeDisp', 'nodeDOFs', 'nodeReaction', 'eleResponse', 'eigen', 'nodeEigenvector', 'remove', 'modalProperties',
            'responseSpectrumAnalysis', 'rayleigh', 'getLoadFactor']

for _nome in COMANDOS:
    tcl.createcommand(_nome, _comando(_nome))
tcl.createcommand('timeSeries', _timeSeries)
tcl.createcommand('pattern', _pattern)
tcl.createcommand('printA', _printA)
tcl.createcommand('version', _version)

if __name__ == '__main__':
    tcl.call('set', 'argv', tcl.call('list', *sys.argv[2:]))
    tcl.call('set', 'argc', len(sys.argv) - 2)
    try:
        tcl.evalfile(sys.argv[1])
    except tkinter.TclError as erro:
        sys.stderr.write('erro no script Tcl: %s\n' % erro)
        sys.exit(1)
