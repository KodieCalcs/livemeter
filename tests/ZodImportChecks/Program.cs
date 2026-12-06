using System.Text.Json;
using System.Text.Json.Nodes;
using LiveMeter;
void Check(bool condition,string name){if(!condition)throw new Exception(name);}
string empty="{\"format\":\"ZOD\",\"version\":1,\"characters\":[],\"discs\":[],\"wengines\":[]}";
var clean=ZodImport.Convert(empty);Check(clean.Characters==67&&clean.AddedCharacters==67,"All server characters unlocked even without live ownership");
var cleanTop=ZodImport.Fields(clean.Save);var cleanAv=ZodImport.Fields(cleanTop.Single(f=>f.Number==2).Data);Check(cleanAv.Count==67,"67 actual avatar records");
Check(cleanAv.Any(a=>ZodImport.Fields(a.Data).Any(f=>f.Number==1&&f.Value==1691)),"Hughie present in cloned inventory");
foreach(var a in cleanAv){var f=ZodImport.Fields(a.Data);Check(f.Single(x=>x.Number==2).Value==60&&f.Single(x=>x.Number==5).Value==6,"Missing character server defaults");Check(f.Where(x=>x.Number==11).All(x=>x.Value==0),"No dangling starter disc links");}
void Reject(string json,string name){try{ZodImport.Convert(json);}catch(Exception ex)when(ex is InvalidDataException or JsonException){Console.WriteLine("PASS reject "+name);return;}throw new Exception("Accepted invalid "+name);}
Reject("{}","non-ZOD");Reject("{","malformed JSON");Reject(empty.Replace("\"version\":1","\"version\":2"),"unsupported version");Reject(empty.Replace("\"wengines\":[]","\"wrong\":[]"),"missing inventory category");
Console.WriteLine("PASS empty inventory unlocks full roster with no dangling inventory references");
if(args.Length==2){
 var json=File.ReadAllText(args[0]);using var src=JsonDocument.Parse(json);var r=ZodImport.Convert(json);var top=ZodImport.Fields(r.Save);
 List<List<ZodImport.Field>> Items(int n)=>ZodImport.Fields(top.Single(f=>f.Number==n).Data).Select(f=>ZodImport.Fields(f.Data)).ToList();
 var av=Items(2);var engines=Items(3);var discs=Items(4);Check(av.Count==67,"Full roster");Check(engines.Count==722&&discs.Count==1245,"Exact supplied inventory counts");
 ulong Value(List<ZodImport.Field> f,int n)=>f.FirstOrDefault(x=>x.Number==n)?.Value??0;
 Check(engines.Select(x=>Value(x,1)).Distinct().Count()==engines.Count,"Unique engine IDs");Check(discs.Select(x=>Value(x,1)).Distinct().Count()==discs.Count,"Unique disc IDs");
 foreach(var a in av){var wid=Value(a,10);Check(wid==0||(wid>=0x10000&&engines.Any(w=>Value(w,1)+0x10000==wid)),"Valid engine reference");var equipped=a.Where(x=>x.Number==11).ToArray();Check(equipped.Length==6,"Six equipped disc slots");for(int i=0;i<6;i++)if(equipped[i].Value!=0){var d=discs.Single(x=>Value(x,1)+0x20000==equipped[i].Value);Check(Value(d,2)%10==(ulong)i+1,"Correct disc slot");}}
 int index=0;foreach(var w in src.RootElement.GetProperty("wengines").EnumerateArray()){var target=engines[index++];Check(Value(target,3)==(ulong)Math.Max(1,w.GetProperty("level").GetInt32()),"Engine level");Check(Value(target,4)==(ulong)w.GetProperty("modification").GetInt32(),"Modification has no erroneous +1");Check(Value(target,5)==(ulong)w.GetProperty("phase").GetInt32(),"Engine phase");}
 index=0;foreach(var d in src.RootElement.GetProperty("discs").EnumerateArray()){var target=discs[index++];Check(Value(target,3)==(ulong)d.GetProperty("level").GetInt32(),"Disc level");var properties=target.Where(x=>x.Number==5).Select(x=>ZodImport.Fields(x.Data)).ToList();var subs=d.GetProperty("substats").EnumerateArray().Where(s=>s.GetProperty("key").GetString()!="").ToList();Check(properties.Count==1+subs.Count,"No invented substats");for(int i=0;i<subs.Count;i++)Check(Value(properties[i+1],3)==(ulong)subs[i].GetProperty("upgrades").GetInt32(),"Exact captured total rolls");}
 Check(r.AddedCharacters==67-src.RootElement.GetProperty("characters").GetArrayLength(),"Imported characters plus missing server agents cover current roster");
 var bad=JsonNode.Parse(json);bad["discs"][0]["mainStatKey"]="invented";Reject(bad.ToJsonString(),"unknown stat");bad=JsonNode.Parse(json);bad["wengines"][1]["location"]=bad["wengines"][0]["location"].GetValue<string>();Reject(bad.ToJsonString(),"duplicate equipped engine");
 File.WriteAllBytes(args[1],r.Save);Console.WriteLine($"PASS supplied ZOD: {av.Count} agents, {discs.Count} discs, {engines.Count} engines; exact roll counts, levels, modification, phases and valid equipment links");
}
