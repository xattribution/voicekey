# Trains small word taggers that mark which spoken words to delete.
import json,re,random,sys,time,os,numpy as np,torch
from transformers import AutoTokenizer,AutoModelForTokenClassification,get_linear_schedule_with_warmup
random.seed(7); torch.manual_seed(7)
bare=lambda w:re.sub(r"[^\w@.']",'',w.lower()).strip(".'")
def align(raw,clean):
    """Labels for raw words, 1 = delete. Matches from the end, so the later of two equal choices is kept."""
    R=raw.split(); C=clean.split(); r=[bare(w) for w in R]; c=[bare(w) for w in C if bare(w)]
    y=[1]*len(R); j=len(c)-1
    for i in range(len(R)-1,-1,-1):
        if j>=0 and r[i]==c[j]: y[i]=0; j-=1
    return (R,y) if j<0 else None
rows=[json.loads(l) for l in open('/content/data.jsonl')]
pairs=[];clean=[];traps=[]
for r in rows:
    if r[0]=='pair':
        a=align(r[1],r[2])
        if a and 0<sum(a[1])<0.85*len(a[1]) and len(a[0])<=80: pairs.append(a)
    elif r[0]=='trap': traps.append(r[1].split())
    elif r[0]=='clean': clean.append(r[1].split())
random.shuffle(pairs);random.shuffle(clean);random.shuffle(traps)
print('usable pairs',len(pairs),'of',sum(r[0]=='pair' for r in rows),'clean',len(clean),'traps',len(traps),flush=True)
# --- real conversational text: every word was meant
import pyarrow.parquet as pq
from huggingface_hub import hf_hub_download,HfApi
SLIPS=re.compile(r"no,? wait|wait,? no|scratch that|i mean,|make that|or rather|\bum\b|\buh\b|\ber\b|never mind|\.\.\.|—|--|\*|http|[<>{}\[\]|#_]",re.I)
CUEW=re.compile(r"\b(actually|sorry|wait|i mean|no|rather|well|like|you know|instead|not|oh|right|maybe|or|make|scratch|forget|really|very|that that|had had)\b",re.I)
real=[];rcue=[]
def take(t):
    t=re.sub(r'\s+',' ',t).strip(); n=len(t.split())
    if not 2<=n<=60 or SLIPS.search(t) or not t.isascii(): return
    w=t.split()
    if any(bare(a)==bare(b) and bare(a) not in('that','had','very','no','really','so','bye','ha') for a,b in zip(w,w[1:])): return
    (rcue if len(CUEW.findall(t))>=1 and random.random()<.5 else real).append(w)
f=[x for x in HfApi().list_repo_files('allenai/soda',repo_type='dataset') if 'train' in x and x.endswith('parquet')][0]
for r in pq.read_table(hf_hub_download('allenai/soda',f,repo_type='dataset'),columns=['dialogue']).to_pylist()[:60000]:
    for t in r['dialogue']:
        if random.random()<.4: take(t)
f=[x for x in HfApi().list_repo_files('OpenAssistant/oasst1',repo_type='dataset') if 'train' in x and x.endswith('parquet')][0]
for r in pq.read_table(hf_hub_download('OpenAssistant/oasst1',f,repo_type='dataset'),columns=['text','lang','role']).to_pylist():
    if r['lang']=='en' and r['role']=='prompter': take(r['text'])
random.shuffle(real);random.shuffle(rcue); real=real[:120000]; rcue=rcue[:60000]; print('real',len(real),'with cue words',len(rcue),flush=True)
print('   e.g.',[' '.join(x) for x in rcue[:4]],flush=True)
ev=lambda L:(L[:len(L)//12],L[len(L)//12:])
vp,pairs=ev(pairs); vt,traps=ev(traps); vc,clean=ev(clean)
vr,rcue=rcue[:1500],rcue[1500:]
clean=clean*5+real; random.shuffle(clean)
# --- made-up slips on top of clean sentences
CL={'day':'Monday Tuesday Wednesday Thursday Friday Saturday Sunday tomorrow today tonight'.split(),'month':'January February March April June July August September October November December'.split(),
'num':'one two three four five six seven eight nine ten eleven twelve fifteen twenty thirty forty fifty sixty ninety hundred'.split(),
'color':'red blue green black white gray orange purple yellow brown silver'.split(),
'name':'John Mike Sarah Maria Dave Chris Emily James Alex Kevin Lisa Tom Rachel Steve Brian Karen Dan Laura Eric Megan Tyler Sam Nick Paul Anna Ben Carlos Priya'.split(),
'place':'Denver Dallas Austin Chicago Seattle Boston Tampa Phoenix Honolulu Tokyo London Atlanta Portland Houston Miami'.split(),
'dir':'left right up down north south east west front back top bottom first second third last next inside outside before after'.split()}
WH={w.lower():k for k,v in CL.items() for w in v}
STOP=set('the a an and or but if of to in on at for with from by is are was were be been am do does did have has had will would can could should may might must not no yes i you he she it we they me him her us them my your his its our their this that these those there here what which who whom when where why how so as than then too very just also only'.split())
pool=[bare(w) for s in clean for w in s if bare(w) not in STOP and bare(w).isalpha() and len(bare(w))>3]
CUES=['no wait','no','sorry','i mean','actually','actually make that','make that','or rather','rather','correction','oh wait','wait no','no sorry','i meant','er','uh no','well','no no','my bad','wait','excuse me','um no','or actually','no i mean','no make it','let me rephrase','oops']
KILL=['scratch that','no scratch that','actually scratch that','forget that','no forget that','delete that','strike that','never mind that','actually no','wait no','no wait','ignore that','let me start over']
FILL=['um','uh','er','uhm','um','uh','you know','i mean','like','erm','hmm','well um']
P=lambda *o:random.choice(o)
MEANT=set('that had very really so no yes bye ha many much long far way never again more please go there okay ok one two three four five six seven eight nine ten zero oh hundred too well now knock'.split())
def punct(w,p): return re.sub(r'[,.;:!?]+$','',w)+p
def cue(c):
    w=c.split(); w[-1]+=P(',',',','','.'); 
    if len(w)>1 and random.random()<.35: w[0]+=','
    if random.random()<.5: w[0]=w[0].capitalize()
    return w
def slip(s):
    """One slip added to a clean sentence: words and labels."""
    s=list(s); n=len(s); k=random.random()
    if k<.18:
        i=random.randint(0,n); f=P(*FILL).split(); f[-1]+=P(',',',','',''); 
        if i and random.random()<.6 and s[i-1][-1].isalnum(): s[i-1]+=','
        return s[:i]+f+s[i:],[0]*i+[1]*len(f)+[0]*(n-i)
    if k<.40:
        L=min(n,P(1,1,1,2,2,3,4)); i=random.randint(0,n-L)
        if L==1 and (bare(s[i]) in MEANT or not bare(s[i]).replace("'",'').isalpha()): return s,[0]*n
        a=[re.sub(r'[,.;:!?]+$','',w) for w in s[i:i+L]]
        a[-1]+=P('',',','','...'); 
        if random.random()<.25: f=[P('uh','um')+P(',','')]; a+=f
        return s[:i]+a+s[i:],[0]*i+[1]*len(a)+[0]*(n-i)
    if k<.80 and n>2:
        idx=[i for i,w in enumerate(s) if bare(w) in WH] if random.random()<.75 else []
        idx=idx or [i for i,w in enumerate(s) if bare(w) not in STOP and bare(w).isalpha() and len(bare(w))>3]
        if idx:
            i=random.choice(idx); b=bare(s[i]); alt=random.choice([w for w in CL[WH[b]] if w.lower()!=b]) if b in WH else random.choice(pool)
            back=P(0,0,0,1,1,2,3); st=max(0,i-back)
            if any(w[-1] in '.!?' for w in s[st:i]): st=i
            wrong=[re.sub(r'[,.;:!?]+$','',w) for w in s[st:i]]+[alt+P(',',',','','.',"...")]
            end=i
            if random.random()<.2:   # wrong phrase runs on a little before the correction
                e=min(n,i+1+P(1,2)); tail=[re.sub(r'[,.;:!?]+$','',w) for w in s[i+1:e]]
                if tail: wrong[-1]=alt; wrong+=tail; wrong[-1]+=P(',','.','')
            c=cue(P(*CUES)) if random.random()<.96 else []
            ins=wrong+c
            return s[:st]+ins+s[st:],[0]*st+[1]*len(ins)+[0]*(n-st)
    o=random.choice(clean)
    if k<.92:   # false start
        h=[re.sub(r'[,.;:!?]+$','',w) for w in o[:random.randint(1,6)]]
        if len(o)<=len(h): h=h[:max(1,len(h)//2)]
        if random.random()<.45: h[-1]+=','
        if random.random()<.5: h+=cue(P(*CUES,*FILL))
        return h+s,[1]*len(h)+[0]*n
    c=cue(P(*KILL)); return list(o)+c+s,[1]*(len(o)+len(c))+[0]*n
def shake(w):
    """Speech models punctuate slips unpredictably, so do not let the tagger lean on it."""
    k=random.random()
    if k<.22: w=[re.sub(r'(?<=\w)[,.;:!?…]+$','',x) or x for x in w]
    elif k<.45: w=[(re.sub(r'[,.]+$','',x) or x)+(P(',','.','') if x[-1:] in ',.' else '') if random.random()<.4 else x for x in w]
    return w
def fill(t):
    """Phrases that look like slips and are not."""
    def sub(m):
        k=m.group(1); return P(*pool) if k=='noun' else ' '.join(P(*clean)) if k=='s' else P(*CL[k])
    out=re.sub(r'\{(\w+)\}',sub,t); return (out[0].upper()+out[1:]).split()
KEEP=["wait {num} seconds, then {s}","{s} Wait {num} minutes, then try again.","first unplug the {noun}, wait {num} seconds, then plug it back in.","we need {num}, maybe {num} {noun}s.","there were {num} or {num} of them.","it was {name}, not {name}.","it was the {noun}, not the {noun}.","it's {day}, not {day}.","not the {color} one, the {color} one.","copy that, {s}","no, {s}","no, {s} {s}","sorry, {s}","sorry about the {noun}, {s}","right, so {s}","well, {s}","oh no, {s}","actually, {s}","{s} Actually, {s}","{s} Sorry, {s}","{s} No, {s}","{s} I mean it.","I mean, {s}","we went to {place}, {place}, and {place}.","{name}, {name}, and {name} are coming.","add {noun}, {noun}, and {noun} to the list.","{name} or {name} can do it.","is it {day} or {day}?","the {color} one is fine, and the {color} one is not.","the {noun} is slow, the {noun} is fast.","{num} came on {day} and {num} came on {day}.","turn {dir}, then {dir}, then {dir} again.","it is very, very {color}.","he's really, really good at this.","I know that that is true.","she had had enough of the {noun}.","no, no, {s}","I like it, but I like the other one more.","if it's not {day}, it's {day}.","I said {num}, and I meant {num}.","I thought you said {num}.","the {noun} is at {num}, and the other {noun} is at {num}.","make that call before {num}.","either way, make it {color}.","{s} Hold on, {s}","{s} Wait, {s}","I would rather go on {day}.","I'm sorry about {day}.","change it to {color}.","change it from {color} to {color}.","move it from {day} to {day}.","{s} Okay. {s}","I like {noun}s, I mean, who doesn't?","let's meet {day}, or {day} if that's easier.","do you want {num} or {num}?","call {num} {num} {num} {num}.","the code is {num} {num} {num} {num}.","{s} Never mind.","never mind the {noun}, {s}","forget the {noun}, {s}","scratch the {noun} and it will shine.","I'd say {num}, maybe {num}.","you know {name} better than I do."]
def one():
    k=random.random()
    if k<.17: w,y=random.choice(pairs)
    elif k<.55:
        w,y=slip(random.choice(clean))
        if random.random()<.25:
            f=P('um','uh','uh')+P(',',''); i=random.randint(0,len(w)); near=y[i-1] if i else 0; w=w[:i]+[f]+w[i:]; y=y[:i]+[1]+y[i:]
    elif k<.67: w=random.choice(traps); y=[0]*len(w)
    elif k<.78: w=fill(random.choice(KEEP)); y=[0]*len(w)
    elif k<.90: w=random.choice(rcue); y=[0]*len(w)
    else: w=random.choice(clean); y=[0]*len(w)
    return shake(list(w)),list(y)
def sample():
    w,y=one()
    for _ in range(P(0,0,0,1,1,2,3)):
        a,b=one(); w+=a;y+=b
    return w[:110],y[:110]
exam=[]
for l in open('/content/exam.tsv').read().strip().split('\n'):
    r,c=l.split('\t'); exam.append((r,r if c=='=' else c))
def enc(tok,W,Y=None,L=192):
    e=tok(W,is_split_into_words=True,truncation=True,max_length=L,padding=True,return_tensors='pt')
    lab=torch.full(e['input_ids'].shape,-100)
    for b in range(len(W)):
        prev=None
        for t,i in enumerate(e.word_ids(b)):
            if i is not None and i!=prev and Y is not None: lab[b,t]=Y[b][i]
            prev=i
    return e,lab
def probs(m,tok,W):
    out=[]
    for s in range(0,len(W),64):
        e,_=enc(tok,W[s:s+64])
        with torch.no_grad(): p=m(**{k:v.to(m.device) for k,v in e.items()}).logits.float().softmax(-1)[...,1].cpu()
        for b in range(len(W[s:s+64])):
            d={}
            for t,i in enumerate(e.word_ids(b)):
                if i is not None and i not in d: d[i]=p[b,t].item()
            out.append([d.get(i,0) for i in range(len(W[s+b]))])
    return out
def score(m,tok,th):
    P1=probs(m,tok,[a[0] for a in vp]); okp=sum([int(x>th) for x in p]==a[1] for p,a in zip(P1,vp))/len(vp)
    P2=probs(m,tok,vt+vc+vr); okn=sum(max(p)<=th for p in P2)/len(P2)
    P3=probs(m,tok,[r.split() for r,_ in exam]); good=[0,0,0,0]; miss=[]
    for p,(r,c) in zip(P3,exam):
        o=' '.join(bare(w) for w,x in zip(r.split(),p) if x<=th and bare(w)); g=o==' '.join(bare(w) for w in c.split() if bare(w)); neg=r==c
        good[2*neg]+=g; good[2*neg+1]+=1
        if not g: miss.append((r,o))
    return okp,okn,good,miss
BS=64
MODELS=[a.split('=') for a in sys.argv[1:]]
for name,STEPS in MODELS:
    STEPS=int(STEPS)
    t0=time.time(); tok=AutoTokenizer.from_pretrained(name,use_fast=True); m=AutoModelForTokenClassification.from_pretrained(name,num_labels=2,ignore_mismatched_sizes=True).cuda()
    np_=sum(p.numel() for p in m.parameters())/1e6
    big=np_>50; lr=4e-5 if big else 1.2e-4
    opt=torch.optim.AdamW(m.parameters(),lr=lr,weight_decay=.01); sch=get_linear_schedule_with_warmup(opt,STEPS//15,STEPS); sc=torch.amp.GradScaler()
    W=torch.tensor([2.0,1.0]).cuda(); m.train(); tot=0
    for st in range(STEPS):
        b=[sample() for _ in range(BS)]; e,lab=enc(tok,[x[0] for x in b],[x[1] for x in b])
        with torch.autocast('cuda',dtype=torch.float16):
            lo=m(**{k:v.cuda() for k,v in e.items()}).logits
        loss=torch.nn.functional.cross_entropy(lo.float().view(-1,2),lab.view(-1).cuda(),weight=W,ignore_index=-100)
        opt.zero_grad(); sc.scale(loss).backward(); sc.unscale_(opt); torch.nn.utils.clip_grad_norm_(m.parameters(),1.); sc.step(opt); sc.update(); sch.step(); tot+=loss.item()
        if (st+1)%(STEPS//6)==0:
            m.eval(); a=score(m,tok,.5); m.train(); print(f'{name} {st+1} loss {tot/(STEPS//6):.4f} pairs {a[0]:.3f} untouched {a[1]:.4f} exam fix {a[2][0]}/{a[2][1]} keep {a[2][2]}/{a[2][3]} {time.time()-t0:.0f}s',flush=True); tot=0
    m.eval(); best=None
    for th in (.5,.6,.7,.8,.9,.95):
        a=score(m,tok,th); print(f'RESULT {name} {np_:.1f}M th {th} pairs {a[0]:.3f} untouched {a[1]:.4f} exam fix {a[2][0]}/{a[2][1]} keep {a[2][2]}/{a[2][3]}',flush=True)
        if th==.8: ms=a[3]
    for r,o in ms: print('   MISS',r,'=>',o,flush=True)
    d='/content/models/'+name.split('/')[-1]; m.float().save_pretrained(d); tok.save_pretrained(d)
print('TRAINDONE',flush=True)
