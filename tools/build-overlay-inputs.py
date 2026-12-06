"""Rebuild input metadata from retained public GachaBase HTML; does not execute page scripts.
Usage: python tools/build-overlay-inputs.py <snapshot-directory> [--apply]
"""
from pathlib import Path
import argparse, collections, html, json, re
ap=argparse.ArgumentParser();ap.add_argument('snapshots',type=Path);ap.add_argument('--apply',action='store_true');ap.add_argument('--agents',help='Comma-separated avatar IDs; preserve every other existing skill');ap.add_argument('--report',type=Path);args=ap.parse_args()
selected=set(args.agents.split(',')) if args.agents else None
app=Path(__file__).resolve().parents[1]
catalog=json.loads((app/'overlay-catalog.json').read_text(encoding='utf-8'))
overrides=json.loads((app/'tools/overlay-input-overrides.json').read_text(encoding='utf-8'))
def norm(s):return re.sub('[^a-z0-9]','',s.lower())
def plain(s):
 s=re.sub(r'<img[^>]*alt="([^"]+)"[^>]*>',r' [\1] ',s)
 return re.sub(r'\s+',' ',html.unescape(re.sub('<[^>]*>',' ',s))).strip()
def icon(token):
 if token.startswith('Icon_Normal'):return 'Normal'
 if token.startswith('Icon_SpecialReady'):return 'EX'
 if token.startswith('Icon_Special'):return 'Special'
 if token.startswith('Icon_Ultimate'):return 'Ultimate'
 if token.startswith('Icon_QTE'):return 'Chain'
 if token.startswith('Icon_Switch'):return 'Switch'
 if token.startswith('Icon_Evade'):return 'Dodge'
 return ''
sections={};stats={}
for file in sorted(args.snapshots.glob('*.html')):
 aid=file.stem;s=file.read_text(encoding='utf-8')
 for part in re.split(r'<h4\b[^>]*>',s)[1:]:
  if '</h4>' not in part:continue
  title,body=part.split('</h4>',1);title=plain(title);body=plain(body)
  # Find the actual button instruction, not an earlier 'to activate' in its condition.
  activation=re.search(r'\b(?:(press|tap)(?:\s+or\s+hold)?|(?:keep\s+)?(holding|hold))\s+\[Icon_[^\]]+\]',body,re.I)
  opening=body[activation.start():activation.start()+500] if activation else body[:650]
  # First sentence/activation clause is sufficient for button selection.
  opening=re.split(r'\b(?:(?:to |and )?activate|to launch|to enter|to unleash|to perform)\b',opening,maxsplit=1,flags=re.I)[0]
  tokens=re.findall(r'\[(Icon_[^\]]+)\]',opening)
  token=tokens[0] if tokens else ''
  optional=bool(re.search(r'(?:press|tap|repeatedly press)\s+or\s+hold',opening,re.I)) or bool(re.search(r'\bpress\b.*?\bor\s+hold\b',opening,re.I))
  required=bool(activation and activation.group(2)) and not optional
  mode='direct' if token else 'unknown'
  input_icon=icon(token)
  if title=='Chain Attack' or title.startswith('Chain Attack:'):mode='direct';input_icon='Chain';required=False;optional=False
  if body.lower().startswith('automatically activates'):mode='automatic';required=False
  if not token and any(x in opening.lower() for x in ['automatically','use another active character','when trigger has purge']):mode='automatic'
  candidate={'title':title,'mode':mode,'icon':input_icon,'hold':required,'holdMode':'optional' if optional else 'required' if required else 'tap' if token else 'unknown','instruction':opening}
  key=(aid,norm(title))
  if key not in sections or sections[key]['mode']!='direct' or mode=='direct':sections[key]=candidate
 # Official move-list input diagrams cover description keys that are missing/untranslated.
 for section in re.findall(r'<section\b[^>]*id="move-[^"]+"[^>]*>(.*?)</section>',s,re.S):
  text=plain(section)
  token_match=re.search(r'\[(Icon_[^\]]+)\]',text)
  if not token_match:continue
  title=re.sub(r'^\d+\s+','',text[:token_match.start()]).strip()
  key=(aid,norm(title))
  if key in sections and sections[key]['mode']=='unknown':
   sections[key].update(mode='direct',icon=icon(token_match[1]),hold=False,holdMode='tap',instruction=text)
 # Explicit stat-title/ID relationships, no fuzzy name matching or ordinal assumptions.
 current=None
 for m in re.finditer(r'is_title:(true|false),name:\{key:"(?:\\.|[^"\\])*",text:("(?:\\.|[^"\\])*"),.*?skill_data_ids:\[([\d,]*)\]',s):
  title=json.loads(m[2])
  if m[1]=='true':current=title
  if m[3] and current:
   for sid in m[3].split(','):stats[sid]=current
report=[]
for sid,skill in catalog['skills'].items():
 aid=str(int(sid)//1000)
 if selected is not None and aid not in selected:continue
 override=overrides.get(sid,{})
 title=override.get('title') or skill['name']
 rule=sections.get((aid,norm(title)))
 method='exact-kit-title'
 if rule is None and sid in stats:
  rule=sections.get((aid,norm(stats[sid])))
  method='explicit-stat-id-title'
 if override:method='reviewed-override'
 if rule is None:rule={'mode':'unknown','icon':'','hold':False,'holdMode':'unknown','instruction':''}
 rule=dict(rule)
 if override.get('mode'):rule['mode']=override['mode']
 if override.get('holdOverride') is not None:rule['hold']=override['holdOverride'];rule['holdMode']='conditional' if override.get('mode')=='conditional' else 'optional' if not override['holdOverride'] else 'required'
 if override.get('icon'):rule['icon']=override['icon']
 if rule['mode']=='conditional':rule['mode']='direct' # same move supports alternate activation, not always held
 if rule['mode']=='unknown':rule['icon']='';rule['hold']=False
 if rule['mode']=='automatic':rule['hold']=False;rule['holdMode']='not-applicable'
 elif rule['mode']=='direct' and rule['holdMode']=='unknown':rule['holdMode']='selection' if rule['icon']=='Chain' else 'not-required'
 skill['inputMode']=rule['mode'];skill['hold']=rule['hold'];skill['holdMode']=rule['holdMode']
 if rule['icon']:skill['icon']=rule['icon']
 row={'id':sid,'agent':skill['agent'],'name':skill['name'],'kitTitle':title,'method':method,**rule,'reason':override.get('reason',''),'source':override.get('source',f'https://zzz.gachabase.net/agents/{aid}/{aid}/beta')}
 report.append(row)
summary={'total':len(report),'modes':dict(collections.Counter(r['mode'] for r in report)),'holdModes':dict(collections.Counter(r['holdMode'] for r in report)),'requiredHoldIds':[r['id'] for r in report if r['hold']],'unresolved':[r for r in report if r['mode']=='unknown'],'entries':report}
(args.report or app/'tools/overlay-input-audit.json').write_text(json.dumps(summary,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
if args.apply:(app/'overlay-catalog.json').write_text(json.dumps(catalog,ensure_ascii=False,separators=(',',':'))+'\n',encoding='utf-8')
print(json.dumps({k:summary[k] for k in ['total','modes','holdModes']},indent=2))
for r in summary['unresolved']:print(r['id'],r['agent'],r['name'],r['instruction'][:100])
