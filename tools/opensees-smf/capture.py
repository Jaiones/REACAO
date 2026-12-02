# Executa um modelo .tcl do OpenSees (repositório amaelkady/OpenSEES_Models_SMF) num interpretador Tcl, encaminhando
# os comandos ao OpenSeesPy (referência) e registrando o modelo (para montar o mesmo modelo no Reação).
import sys, os, json, re, tkinter
import openseespy.opensees as ops

src_dir, model_file, out = sys.argv[1], sys.argv[2], sys.argv[3]
mode = sys.argv[4] if len(sys.argv) > 4 else "eigen"
os.chdir(src_dir)
tcl = tkinter.Tcl()
record = {"nodes": {}, "fix": [], "mass": [], "materials": {}, "elements": [], "equalDOF": [], "transf": {}, "loads": [], "patterns": []}
current_pattern = [None]

def num(x):
    try:
        return float(x)
    except ValueError:
        return x

def conv(args):
    out = []
    for a in args:
        try:
            if re.fullmatch(r"[-+]?\d+", a):
                out.append(int(a))
            else:
                out.append(float(a))
        except ValueError:
            out.append(a)
    return out

def make(name, recorder=None, passthrough=True):
    def cmd(*args):
        a = conv(list(args))
        if recorder:
            recorder(a)
        if passthrough:
            r = getattr(ops, name)(*a)
            if isinstance(r, (list, tuple)):
                return " ".join(str(x) for x in r)
            return "" if r is None else str(r)
        return ""
    tcl.createcommand(name, cmd)

make("model")
make("node", lambda a: record["nodes"].__setitem__(a[0], a[1:3]))
make("fix", lambda a: record["fix"].append(a))
make("mass", lambda a: record["mass"].append(a))
make("uniaxialMaterial", lambda a: record["materials"].__setitem__(a[1], a))
make("geomTransf", lambda a: record["transf"].__setitem__(a[1], a[0]))
make("element", lambda a: record["elements"].append(a))
make("equalDOF", lambda a: record["equalDOF"].append(a))
make("rigidLink", lambda a: record["equalDOF"].append(["rigidLink"] + a))
def load_rec(a):
    record["loads"].append([current_pattern[0]] + a)
make("load", load_rec)
make("eleLoad")
make("timeSeries")
make("constraints"); make("numberer"); make("system"); make("test"); make("algorithm"); make("integrator"); make("analysis")
make("analyze"); make("loadConst"); make("wipeAnalysis"); make("setTime"); make("remove"); make("reset")
make("nodeDisp"); make("nodeReaction"); make("reactions"); make("getTime"); make("eleResponse"); make("nodeEigenvector"); make("rayleigh")
make("region")
def eig(*args):
    a = conv(list(args))
    lam = ops.eigen(*a)
    record.setdefault("eigenvalues", []).append(list(lam))
    return " ".join(str(x) for x in lam)
tcl.createcommand("eigen", eig)
make("wipe")
tcl.createcommand("recorder", lambda *a: "")
tcl.createcommand("record", lambda *a: "")
tcl.createcommand("logFile", lambda *a: "")
tcl.createcommand("printA", lambda *a: "")
tcl.createcommand("print", lambda *a: "")
def pattern_cmd(*args):
    a = conv(list(args))
    current_pattern[0] = a[1]
    record["patterns"].append(a[:2])
    body = a[-1]
    ops.pattern(*a[:-1]) if a[0] != "UniformExcitation" else ops.pattern(*a)
    if a[0] == "Plain":
        tcl.eval(body)
    return ""
tcl.createcommand("pattern", pattern_cmd)

text = open(model_file, encoding="latin-1").read()
text = re.sub(r"set\s+EQ\s+1;", "set  EQ 0;", text)
if mode == "pushover":
    text = re.sub(r"set\s+PO\s+0;", "set  PO 1;", text)
text = text.replace("source DisplayModel3D.tcl;", "proc DisplayModel3D args {}").replace("source DisplayPlane.tcl;", "proc DisplayPlane args {}")
tcl.createcommand("puts_cap", lambda *a: "")
try:
    tcl.eval(text)
except tkinter.TclError as e:
    print("TclError:", e)
periods = []
if os.path.exists("EigenPeriod.out"):
    periods = [float(x) for x in open("EigenPeriod.out").read().split()]
record["periods"] = periods
json.dump(record, open(out, "w"))
print("períodos OpenSees:", periods, "nós:", len(record["nodes"]), "elementos:", len(record["elements"]))
