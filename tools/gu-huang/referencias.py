# Referências do OpenSees (OpenSeesPy) para os exemplos do livro de Gu e Huang, transcritos dos model.tcl.
import json, math
import openseespy.opensees as ops
out = {}

def ch02():
    ops.wipe(); ops.model('basic','-ndm',2,'-ndf',2)
    for n,x,y in [(1,0,0),(2,144,0),(3,168,0),(4,72,96)]: ops.node(n,x,y)
    for n in (1,2,3): ops.fix(n,1,1)
    ops.uniaxialMaterial('Elastic',1,3000.0)
    ops.element('truss',1,1,4,10.0,1); ops.element('truss',2,2,4,5.0,1); ops.element('truss',3,3,4,5.0,1)
    ops.timeSeries('Linear',1); ops.pattern('Plain',1,1); ops.load(4,100.0,-50.0)
    ops.constraints('Transformation'); ops.numberer('RCM'); ops.system('BandSPD'); ops.test('NormDispIncr',1e-6,6)
    ops.algorithm('Newton'); ops.integrator('LoadControl',0.1); ops.analysis('Static'); ops.analyze(10)
    static = ops.nodeDisp(4); ops.reactions(); R = [ops.nodeReaction(n) for n in (1,2,3)]
    ops.wipeAnalysis(); ops.loadConst('-time',0.0); ops.mass(4,100.0,100.0)
    ops.timeSeries('Path',2,'-dt',0.01,'-filePath','ch02_elcentro.txt','-factor',3)
    ops.pattern('UniformExcitation',2,1,'-accel',2)
    ops.constraints('Transformation'); ops.numberer('RCM'); ops.system('BandSPD'); ops.test('NormDispIncr',1e-6,6)
    ops.algorithm('Newton'); ops.integrator('Newmark',0.5,0.25); ops.analysis('Transient')
    hist = []
    for k in range(2000):
        ops.analyze(1,0.01); hist.append(ops.nodeDisp(4))
    out['ch02'] = {'static': static, 'reactions': R, 'disp4': hist}

def ch041():
    ops.wipe(); ops.model('basic','-ndm',2,'-ndf',3)
    for n,y in [(1,0),(2,3.0),(3,6.0)]: ops.node(n,0,y)
    ops.fix(1,1,1,1); ops.geomTransf('Linear',1)
    ops.element('elasticBeamColumn',1,1,2,0.25,3.0e10,5.2e-3,1); ops.element('elasticBeamColumn',2,2,3,0.25,3.0e10,5.2e-3,1)
    ops.timeSeries('Linear',1); ops.pattern('Plain',1,1); ops.load(2,0,-1e5,0); ops.load(3,0,-1e5,0)
    ops.constraints('Plain'); ops.numberer('Plain'); ops.system('BandGeneral'); ops.test('NormDispIncr',1e-8,6)
    ops.algorithm('Newton'); ops.integrator('LoadControl',0.1); ops.analysis('Static'); ops.analyze(10)
    static = [ops.nodeDisp(2), ops.nodeDisp(3)]
    ops.mass(2,1e4,0,0); ops.mass(3,1e4,0,0); ops.loadConst('-time',0.0)
    ops.timeSeries('Path',2,'-dt',0.02,'-filePath','ch04_tabas.txt','-factor',9.8)
    ops.pattern('UniformExcitation',2,1,'-accel',2)
    w1 = math.sqrt(ops.eigen('-fullGenLapack',1)[0]); a1 = 0.02*2/w1
    ops.rayleigh(0,0,a1,0)
    ops.wipeAnalysis(); ops.constraints('Plain'); ops.numberer('Plain'); ops.system('BandGeneral'); ops.test('NormDispIncr',1e-8,10)
    ops.algorithm('Newton'); ops.integrator('Newmark',0.5,0.25); ops.analysis('Transient')
    hist = []; base = []
    for k in range(1000):
        ops.analyze(1,0.02); hist.append(ops.nodeDisp(3)); ops.reactions(); base.append(ops.nodeReaction(1))
    out['ch041'] = {'static': static, 'omega1': w1, 'disp3': hist, 'reaction1': base}

def ch11():
    ops.wipe(); ops.model('basic','-ndm',2,'-ndf',2)
    for n,x in [(1,0),(2,10.0),(3,20.0)]: ops.node(n,x,0)
    ops.fix(1,1,1); ops.fix(2,0,1); ops.fix(3,0,1)
    ops.uniaxialMaterial('Steel01',1,248200,2.0e8,0.05)
    ops.element('truss',1,1,2,0.1,1); ops.element('truss',2,2,3,0.1,1)
    ops.timeSeries('Path',1,'-time',0,0.5,1.0,10000.0,'-values',0,0.5,1.0,1.0)
    ops.pattern('Plain',1,1); ops.load(3,2e4,0.0)
    ops.constraints('Transformation'); ops.test('NormDispIncr',1e-12,25); ops.algorithm('Newton'); ops.numberer('RCM'); ops.system('BandGeneral')
    ops.integrator('LoadControl',0.1); ops.analysis('Static'); ops.analyze(10)
    static = [ops.nodeDisp(2), ops.nodeDisp(3)]
    ops.wipeAnalysis()
    ops.timeSeries('Path',2,'-dt',0.01,'-filePath','ch11_el.txt','-factor',300)
    ops.pattern('UniformExcitation',2,1,'-accel',2)
    for n in (1,2,3): ops.mass(n,100.0,0.0)
    ops.constraints('Transformation'); ops.test('NormDispIncr',1e-12,25); ops.algorithm('Newton'); ops.numberer('RCM'); ops.system('BandGeneral')
    ops.integrator('Newmark',0.5,0.25); ops.analysis('Transient')
    hist = []; force = []; times = []
    for k in range(100):
        ops.analyze(1,0.01); times.append(ops.getTime()); hist.append([ops.nodeDisp(2,1), ops.nodeDisp(3,1)]); force.append(ops.eleResponse(1,'axialForce')[0])
    out['ch11'] = {'static': static, 'times': times, 'disp': hist, 'force1': force}

ch02(); ch041(); ch11()
json.dump(out, open('ref.json','w'))
print('ch02 estático', out['ch02']['static'], 'pico', max(abs(d[0]) for d in out['ch02']['disp4']))
print('ch04.1 estático', out['ch041']['static'], 'w1', out['ch041']['omega1'], 'pico', max(abs(d[0]) for d in out['ch041']['disp3']))
print('ch11 estático', out['ch11']['static'], 't', out['ch11']['times'][:2], 'pico F', max(map(abs,out['ch11']['force1'])), 'pico u3', max(abs(d[1]) for d in out['ch11']['disp']))
