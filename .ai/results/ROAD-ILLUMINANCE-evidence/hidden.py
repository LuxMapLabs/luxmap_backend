import csv,sys
rows=[(float(c),p) for s,p,c,o in csv.reader(open(sys.argv[1])) if s=="SEG-004"]
w=rows[1:]
def show(label,x):
    d=(x[-1][0]-x[0][0])/(len(x)-1); g=[round(b[0]-a[0],1) for a,b in zip(x,x[1:])]
    print(f"{label}: poles={[p for _,p in x]} gaps={g} d={d:.2f} m, max deviation={max(abs(v-d) for v in g)/d:.1%}")
    return d
print("Simulated: drop poles the caller cannot see (no inter-commune poles exist in luxmap_dev)")
a=show("all poles        ",w); b=show("1 middle hidden  ",w[:2]+w[3:]); c=show("alternate hidden ",w[::2])
print(f"d overstated x{c/a:.2f} with alternate poles hidden -> Eavg understated to {a/c:.0%} of its value")
