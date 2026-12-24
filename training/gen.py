# Training text for the cleanup tagger, written by a local LLM through Ollama.
import json,re,random,sys,time,subprocess,urllib.request,concurrent.futures as cf
MODEL,PAR,OUT=sys.argv[1],int(sys.argv[2]),'/content/data.jsonl'
random.seed(1)
TOPICS='''work email to a boss|text to a spouse|message to a contractor|IT help ticket|grocery and errands|travel plans|a car repair|homelab servers and networking|3D printing a part|a video game with friends|a software bug report|instructions to an AI coding assistant|a question for an AI assistant|military staff update|exercise planning|a school assignment|doctor or dentist appointment logistics|a birthday party|home renovation|a budget or invoice|a customer order|a sports practice schedule|cooking a recipe|a job interview follow-up|a complaint to a company|a review of a restaurant|a meeting summary|notes to self|a social media post|directions to a place|a landlord or tenant issue|pets|a weather-related change of plan|shipping and packages|hiring and staffing|a marketing idea|a science explanation|a family vacation|gardening|music and concerts|a warehouse inventory|electrical wiring|a photography shoot|a church or club event|space and satellites|a maintenance log|a legal or HR question|a sales call|a wedding|fishing or hiking'''.split('|')
STYLES=['short casual one-liners','full professional sentences','questions','commands and requests','long rambling sentences of 20 to 40 words','sentences with times, dates or numbers','sentences with names of people and places','technical sentences with product or file names','two short sentences each','emotional or opinionated remarks']
KINDS=['replaces a wrong name, day, time, number, place or thing with the right one, using a cue such as "no wait", "sorry", "I mean", "actually", "make that", "no", "or rather", "correction", "oh wait", "well"',
 'starts the sentence one way, drops it, and restarts it differently, with no cue word at all',
 'says a whole thought, cancels it with something like "scratch that", "no, forget that" or "actually never mind that", then says what they want instead',
 'corrects themselves and repeats a few words of the sentence while doing it, like "send it to the front desk, no, to the back office"',
 'mixes ums, uhs, "you know", "like" or "I mean" used as empty filler, repeated words, and one self-correction',
 'corrects a verb or an action, like "open, no, close the valve"',
 'corrects themselves twice in one message, or corrects the end of one sentence at the start of the next, like "Send five copies. Actually, make that seven copies."']
TRAPS=['actually','no','wait','sorry','I mean','make that','scratch','rather','correction','well','or','you know','like','never mind','forget','instead','not','oh','right','okay so','hold on','kind of','really','I meant','change it to','that that / had had / very very / no no','a list of similar items','two sentences with the same start','a contrast such as "not Friday but Thursday"','maybe']
def ask(p):
    b={'model':MODEL,'stream':False,'think':False,'keep_alive':'30m','options':{'temperature':1.0,'top_p':0.95,'num_ctx':3072,'num_predict':1300,'seed':random.randrange(1<<30)},'messages':[{'role':'user','content':p}]}
    r=urllib.request.Request('http://127.0.0.1:11434/api/chat',json.dumps(b).encode(),{'Content-Type':'application/json'})
    return json.load(urllib.request.urlopen(r,timeout=900))['message']['content']
def lines(s): return [re.sub(r'^\s*(?:\d+[.)]|[-*•])\s*','',l).strip().strip('"') for l in s.split('\n') if l.strip()]
def job(k):
    kind,topic,extra=k
    try:
        if kind=='pair':
            t=ask(f'''People dictate messages by voice and correct themselves out loud. Write 12 realistic examples about: {topic}. In each one the speaker {extra}.

Each line has the exact words spoken, then |||, then the message they meant. The meant message must be made ONLY by deleting words from the spoken one: same words, same order, nothing added or changed. Everything unrelated to the slip stays. Vary the wording, length and position of the slip. No numbering, no commentary.

Example of the format:
Can you drop the keys at the office, no wait, at the house before noon? ||| Can you drop the keys at the house before noon?''')
            return [('pair',)+tuple(x.strip() for x in l.split('|||')) for l in lines(t) if l.count('|||')==1]
        if kind=='trap':
            t=ask(f'''Write 15 natural dictated messages about: {topic}. Every one must use this in its normal, meaningful sense: {extra}. The speaker never corrects themselves, never repeats by accident, and uses no filler. Every word is intended. Vary position, length and sentence type. One message per line. No numbering, no commentary.''')
        else:
            t=ask(f'''Write 18 different things a person would dictate about: {topic}. Style: {extra}. They speak cleanly, with no filler and no self-correction. One per line. No numbering, no commentary.''')
        return [(kind,l) for l in lines(t) if 1<=len(l.split())<=60]
    except Exception as e: return [('err',str(e)[:100])]
jobs=[('pair',t,x) for t in TOPICS for x in KINDS for _ in range(3)]+[('trap',t,x) for t in TOPICS for x in random.sample(TRAPS,14)]+[('clean',t,x) for t in TOPICS for x in STYLES]
random.shuffle(jobs); LIMIT=float(sys.argv[3])*60; t0=time.time(); n=0; c={}
with open(OUT,'a') as f, cf.ThreadPoolExecutor(PAR) as ex:
    it=iter(jobs); live=set()
    while True:
        while len(live)<PAR and time.time()-t0<LIMIT:
            j=next(it,None)
            if j is None: break
            live.add(ex.submit(job,j))
        if not live: break
        d,live=cf.wait(live,return_when=cf.FIRST_COMPLETED)
        for x in d:
            for r in x.result(): c[r[0]]=c.get(r[0],0)+1; f.write(json.dumps(r)+'\n')
            n+=1
        f.flush()
        if n%50<len(d): print(n,'/',len(jobs),round(time.time()-t0),'s',c,flush=True)
print('GENDONE',c,flush=True)
