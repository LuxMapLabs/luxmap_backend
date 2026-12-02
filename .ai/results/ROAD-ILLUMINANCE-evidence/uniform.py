import csv,random,sys
from collections import defaultdict
seg=defaultdict(list)
for s,p,c,o in csv.reader(open(sys.argv[1])): seg[s].append((float(c),p,float(o)))
def dev(x):
    g=[b-a for a,b in zip(x,x[1:])]; d=(x[-1]-x[0])/(len(x)-1)
    return max(abs(v-d) for v in g)/d if d>0 else 9
print("field poles",sum(map(len,seg.values())),"| poles >25 m off line:",[(s,p,round(o,1)) for s,v in seg.items() for c,p,o in v if o>25])
for t in(.10,.15,.20):
    out=[];tot3=0
    for s,v in seg.items():
        best=None
        for i in range(len(v)):
            for j in range(i+2,len(v)):
                w=v[i:j+1]
                if any(o>25 for _,_,o in w): continue
                if dev([c for c,_,_ in w])<=t and (best is None or len(w)>best[0]): best=(len(w),w[0][1],w[-1][1],round((w[-1][0]-w[0][0])/(len(w)-1),1))
        if best: out.append((s,)+best)
    print(f"threshold {t:.0%}: segments with a passing range >=3 poles: {len(out)}; >=5 poles: {sum(o[1]>=5 for o in out)}")
    for o in sorted(out,key=lambda o:-o[1])[:5]: print("   longest",o)
print("\nMonte Carlo: truly even 30 m spacing, independent along-road error per pole, P(pass) %, 20000 runs, seed 1")
random.seed(1);N=20000
for sd in(1,2,3,5):
    for t in(.10,.20):
        r=[]
        for n in(3,5,10):
            r.append(f"n={n}: {100*sum(dev([30*k+random.gauss(0,sd) for k in range(n)])<=t for _ in range(N))/N:5.1f}")
        print(f"  sd={sd} m, threshold {t:.0%}  "+"  ".join(r))
