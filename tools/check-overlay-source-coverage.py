"""Independent current kit stat-ID coverage gate. Usage: python tools/check-overlay-source-coverage.py <retained-kit-html-directory>"""
from pathlib import Path
import json,re,sys
app=Path(__file__).resolve().parents[1]
c=json.loads((app/'overlay-catalog.json').read_text(encoding='utf-8'))
missing=[]; linked=set()
for agent in c['agents']:
 aid=str(agent['id']); page=Path(sys.argv[1],aid+'.html')
 text=page.read_text(encoding='utf-8'); current=None
 for m in re.finditer(r'is_title:(true|false),name:\{key:"(?:\\.|[^"\\])*",text:("(?:\\.|[^"\\])*"),.*?skill_data_ids:\[([\d,]*)\]',text):
  if m[1]=='true':current=json.loads(m[2])
  if not current:continue
  for sid in filter(None,m[3].split(',')):
   linked.add(sid)
   if sid not in c['skills']:missing.append((agent['name'],sid,current))
assert not missing,missing
assert len(linked)>1000, 'Source parser failed or incomplete snapshots'
assert all(s['inputMode'] in ['direct','automatic'] for s in c['skills'].values())
assert all(a.get('animatorAliases') for a in c['agents'])
print(f'PASS: {len(linked)} independently linked current kit stat IDs, {len(c["agents"])} agents; no missing catalog IDs or unclassified inputs')
