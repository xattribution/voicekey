import sys,torch,json,os,numpy as np,subprocess
subprocess.run([sys.executable,'-m','pip','install','-q','onnx','onnxruntime','onnxscript'])
from transformers import AutoTokenizer,AutoModelForTokenClassification
from onnxruntime.quantization import quantize_dynamic,QuantType
import onnxruntime as ort
d=sys.argv[1]; tok=AutoTokenizer.from_pretrained(d); m=AutoModelForTokenClassification.from_pretrained(d,attn_implementation='eager').eval()
class W(torch.nn.Module):
    def __init__(s): super().__init__(); s.m=m
    def forward(s,input_ids,attention_mask): return s.m(input_ids=input_ids,attention_mask=attention_mask).logits
e=tok('move it to thursday, no wait, friday at three',return_tensors='pt')
os.makedirs('/content/ship',exist_ok=True)
torch.onnx.export(W(),(e['input_ids'],e['attention_mask']),'/content/ship/f32.onnx',input_names=['input_ids','attention_mask'],output_names=['logits'],dynamic_axes={'input_ids':{0:'b',1:'n'},'attention_mask':{0:'b',1:'n'},'logits':{0:'b',1:'n'}},opset_version=17,dynamo=False)
quantize_dynamic('/content/ship/f32.onnx','/content/ship/cleanup.onnx',weight_type=QuantType.QUInt8)
v=tok.get_vocab(); open('/content/ship/cleanup.txt','w',encoding='utf8',newline='\n').write('\n'.join(k for k,_ in sorted(v.items(),key=lambda x:x[1])))
A=ort.InferenceSession('/content/ship/f32.onnx',providers=['CPUExecutionProvider']);B=ort.InferenceSession('/content/ship/cleanup.onnx',providers=['CPUExecutionProvider'])
def run(s,W):
    e=tok(W,is_split_into_words=True,return_tensors='np'); o=s.run(None,{'input_ids':e['input_ids'].astype('int64'),'attention_mask':e['attention_mask'].astype('int64')})[0][0]; p=1/(1+np.exp(o[:,0]-o[:,1])); d={}
    for t,i in enumerate(e.word_ids(0)):
        if i is not None and i not in d: d[i]=float(p[t])
    return [d[i] for i in range(len(W))]
ref=[];flip=0;n=0
for l in open('/content/exam.tsv').read().strip().split('\n'):
    w=l.split('\t')[0].split(); a,b=run(A,w),run(B,w); flip+=sum((x>.8)!=(y>.8) for x,y in zip(a,b)); n+=len(w); ref.append([' '.join(w),b])
json.dump(ref,open('/content/ship/ref.json','w')); print('int8 flips',flip,'of',n,{f:os.path.getsize('/content/ship/'+f)//1000 for f in os.listdir('/content/ship')})
