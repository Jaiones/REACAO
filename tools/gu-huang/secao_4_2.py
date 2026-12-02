import math, json, openseespy.opensees as ops
def run(nonlin):
    ops.wipe(); ops.model('basic','-ndm',2,'-ndf',3)
    for n,x,y in [(1,0,0),(2,12.8,0),(3,0,10.97),(4,12.8,10.97)]: ops.node(n,x,y)
    ops.fix(1,1,1,1); ops.fix(2,1,1,1)
    if nonlin: ops.uniaxialMaterial('Steel01',2,1.47e4,5.74e6,0.01)
    else: ops.uniaxialMaterial('Elastic',2,5.74e6)
    ops.uniaxialMaterial('Elastic',3,4.62e7)
    ops.section('Aggregator',1,3,'P',2,'Mz'); ops.section('Elastic',2,2.49e7,3.72,1.8413)
    ops.geomTransf('Linear',1); ops.geomTransf('Linear',2)
    ops.beamIntegration('Lobatto',1,1,5); ops.beamIntegration('Lobatto',2,2,5)
    ops.element('forceBeamColumn',1,1,3,1,1); ops.element('forceBeamColumn',2,2,4,1,1); ops.element('forceBeamColumn',3,3,4,2,2)
    ops.timeSeries('Linear',1); ops.pattern('Plain',1,1); ops.eleLoad('-ele',3,'-type','-beamUniform',-122.5)
    ops.constraints('Plain'); ops.numberer('Plain'); ops.system('BandGeneral'); ops.test('NormDispIncr',1e-8,6); ops.algorithm('Newton')
    ops.integrator('LoadControl',0.1); ops.analysis('Static'); ops.analyze(10)
    st=[ops.nodeDisp(3), ops.nodeDisp(4)]; ops.reactions(); R=ops.nodeReaction(1)
    ops.mass(3,80.,0,0); ops.mass(4,80.,0,0); ops.loadConst('-time',0.0)
    ops.timeSeries('Path',2,'-dt',0.02,'-filePath','ch04_tabas.txt','-factor',9.8); ops.pattern('UniformExcitation',2,1,'-accel',2)
    w1=math.sqrt(ops.eigen(1)[0]); ops.rayleigh(0,0,0.04/w1,0)
    ops.wipeAnalysis(); ops.constraints('Plain'); ops.numberer('Plain'); ops.system('BandGeneral'); ops.test('NormDispIncr',1e-8,10); ops.algorithm('Newton')
    ops.integrator('Newmark',0.5,0.25); ops.analysis('Transient')
    u=[]
    for k in range(1000): ops.analyze(1,0.02); u.append(ops.nodeDisp(3,1))
    return st,R,w1,u
st,R,w1,u=run(False); _,_,_,un=run(True)
print(st,R,w1,max(map(abs,u)),max(map(abs,un)), max(abs(a-b) for a,b in zip(u,un))/max(map(abs,u)))
p='/home/claude/reacao/tests/Reacao.Solver.Tests/Data/GuHuang/referencias.json'
d=json.load(open(p))
rd=lambda x: float(f"{x:.7g}")
d['ch042']={"static3":[rd(v) for v in st[0]],"reaction1":[rd(v) for v in R],"omega1":w1,"ux3":[rd(v) for v in u]}
json.dump(d,open(p,'w'),separators=(',',':'))
