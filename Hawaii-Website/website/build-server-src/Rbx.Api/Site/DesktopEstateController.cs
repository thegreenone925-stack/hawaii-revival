using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using System.Text.Json;
namespace Rbx.Api.Site;

[ApiController]
[ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
public class DesktopEstateController(AppDb db) : ControllerBase
{
    [HttpGet("/desktop/account")]
    public IActionResult Connect(){
        var me=HttpContext.CurrentUserOrNull();
        if(me==null)return Redirect("/login?returnUrl=%2Fdesktop%2Faccount");
        return Content("""
<!doctype html><title>Rikorl</title><style>body{margin:0;background:#162136;color:white;font:18px system-ui}main{padding:8%}iframe{position:fixed;inset:0;width:100%;height:100%;border:none}</style>
<main>Open the Rikorl desktop app on this PC to play.</main>
<script>
const originPC="http://127.0.0.1:43972",account=__DATA__
if(location.hash==="#desktop"){
const frame=document.createElement("iframe")
frame.src=originPC+"/player"
window.addEventListener("message",async e=>{
if(e.origin!==originPC||e.source!==frame.contentWindow||!["read","buy"].includes(e.data))return
try{
const r=await fetch("/desktop/estate/"+e.data,{method:"POST",headers:{"X-Rikorl-Game":"mansion","X-Account":String(account.Id)}})
if(!r.ok)throw Error()
frame.contentWindow.postMessage({account,state:await r.json()},originPC)
}catch{frame.contentWindow.postMessage({error:true},originPC)}
})
document.body.append(frame)
}
</script>
""".Replace("__DATA__",JsonSerializer.Serialize(new {me.Username,me.Id})),"text/html; charset=utf-8");
    }
    [HttpPost("/desktop/estate/{actionName}")]
    public async Task<IActionResult> State(string actionName){
        var me=HttpContext.CurrentUserOrNull();
        if(me==null)return Unauthorized();
        if(Request.Headers["X-Rikorl-Game"]!="mansion" || actionName is not ("read" or "buy" ))return BadRequest();
        if(Request.Headers["X-Account"]!=me.Id.ToString())return StatusCode(403);
        await using var tx=await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"INSERT INTO rikorl_mansion(uid) VALUES({me.Id}) ON CONFLICT DO NOTHING");
        var s=(await db.Database.SqlQuery<int>($"SELECT stage AS \"Value\" FROM rikorl_mansion WHERE uid={me.Id} FOR UPDATE").ToListAsync()).Single();
        var rate=5L*(s+1)*(s+1);
        var cash=await db.Database.SqlQuery<long>($"SELECT least(1000000000,cash+floor(greatest(0,extract(epoch from now()-stamp)))::bigint*{rate}) AS \"Value\" FROM rikorl_mansion WHERE uid={me.Id}").SingleAsync();
        long Cost(int n)=>n==0?0:25L*n*n;
        if(actionName=="buy" && s<41 && cash>=Cost(s)){
            cash-=Cost(s++);
            await db.Database.ExecuteSqlAsync($"UPDATE rikorl_mansion SET cash={cash},stage={s},stamp=now() WHERE uid={me.Id}");
        }
        var sky=await db.Database.SqlQuery<int>($"SELECT sky AS \"Value\" FROM rikorl_mansion WHERE uid=2").SingleOrDefaultAsync();
        await tx.CommitAsync();
        return Ok(new {stage=s,cash,sky,cost=Cost(s),rate=5L*(s+1)*(s+1)});
    }
}

