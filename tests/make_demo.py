# Makes the pretend chat that Tests.exe runs against:  python make_demo.py <folder>   (needs Pillow)
# Put any short clip.mp4 in <folder>/media to test video too.
import sys,json,base64,io,os,datetime
from PIL import Image,ImageDraw,ImageFont
S=os.path.abspath(sys.argv[1]).replace('\\','/')
for d in ('media','out','projects/demo-project'): os.makedirs(f'{S}/{d}',exist_ok=True)
def shot(kind,w=1280,h=720):
    im=Image.new('RGB',(w,h),(246,245,240) if kind!='dark' else (24,26,32)); d=ImageDraw.Draw(im)
    f=ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',34); g=ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',22)
    ink=(30,30,30) if kind!='dark' else (235,235,235)
    d.rectangle((0,0,w,64),fill=(217,119,87) if kind!='dark' else (45,50,62)); d.text((28,10),{'a':'Checkout page','b':'Orders','dark':'Build output'}.get(kind,kind),font=f,fill='white')
    for i in range(6):
        y=110+i*92; d.rounded_rectangle((40,y,w-40,y+72),14,fill=(255,255,255) if kind!='dark' else (36,40,50),outline=(200,196,186)); d.text((64,y+20),f'Row {i+1}  sample item',font=g,fill=ink); d.rounded_rectangle((w-240,y+16,w-70,y+56),10,fill=(64,140,110))
    return im
def b64(im,fmt='PNG'):
    b=io.BytesIO(); im.save(b,fmt); return base64.b64encode(b.getvalue()).decode()
for i,c in enumerate([(200,70,60),(60,150,90),(60,100,200)]):
    im=Image.new('RGB',(1280,720),c); ImageDraw.Draw(im).text((80,280),f'Demo clip, scene {i+1}',font=ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',90),fill='white'); im.save(f'{S}/media/scene{i}.png')
shot('b',900,1400).save(f'{S}/media/tall.png')
t0=datetime.datetime(2026,12,22,18,0,0); n=[0]; L=[]
def rec(type,**k):
    n[0]+=1; L.append({'parentUuid':None,'isSidechain':False,'type':type,'timestamp':(t0+datetime.timedelta(seconds=n[0]*7)).isoformat()+'Z','cwd':S.replace('/','\\'),**k})
def user(c,**k): rec('user',message={'role':'user','content':c},origin={'kind':'human'},**k)
def asst(b,stop='tool_use'): rec('assistant',message={'role':'assistant','content':[b],'stop_reason':stop})
def tool(i,name,inp,res=None,err=False,start=True):
    asst({'type':'tool_use','id':i,'name':name,'input':inp})
    if start: L.append({'type':'call-started','toolUseId':i,'name':name})
    if res is not None: rec('user',message={'role':'user','content':[{'type':'tool_result','tool_use_id':i,'content':res,'is_error':err}]})
img=lambda im,f='PNG':{'type':'image','source':{'type':'base64','media_type':'image/png','data':b64(im,f)}}
for i in range(30):
    user(f'Older question {i}'); asst({'type':'text','text':f'Older answer {i}. '+'Some words to fill the line. '*6},'end_turn')
user([{'type':'text','text':'<system-reminder>\nsecret app text\n</system-reminder>'},{'type':'text','text':'The checkout button looks off on small screens. Can you fix it and show me?'}])
asst({'type':'text','text':"I'll look at the page first."})
tool('t1','Read',{'file_path':'C:/x/checkout.css'},[{'type':'text','text':'...'}],start=False)
tool('t2','Bash',{'command':'npm test','description':'Run the page tests'},[{'type':'text','text':'fail'}],True)
tool('t3','mcp__preview__screenshot',{},[img(shot('a'))]); tool('t4','mcp__preview__screenshot',{},[img(shot('dark'),'JPEG')])
asst({'type':'text','text':'## Fixed\n\nThe button was using a **fixed width**. It now uses `min-width: 0` and *wraps* properly.\n\n- Works at 320px\n- Keeps its padding\n\n| Screen | Before | After |\n|---|---|---|\n| Phone | Cut off | Fits |\n| Tablet | Fine | Fine |\n\n```css\n.pay { min-width: 0; flex: 1 1 auto; }\n```\nSee [the docs](https://example.com/a_b).'})
tool('t5','SendUserFile',{'files':['media/clip.mp4','media/tall.png','notes.csv'],'caption':'A short recording of the fix.','status':'normal'},[{'type':'text','text':'sent'}])
asst({'type':'text','text':'Anything else you want changed?'},'end_turn')
L.append({'type':'custom-title','customTitle':'Fix the checkout button','sessionId':'x'})
open(f'{S}/projects/demo-project/demo.jsonl','w',encoding='utf-8',newline='\n').write(''.join(json.dumps(x,separators=(',',':'),ensure_ascii=False)+'\n' for x in L))
open(f'{S}/notes.csv','w').write('a,b\n1,2\n')
