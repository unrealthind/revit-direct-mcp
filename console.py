import asyncio,json,sys,os
from pathlib import Path
from mcp import ClientSession,StdioServerParameters
from mcp.client.stdio import stdio_client
async def run():
    async with stdio_client(StdioServerParameters(command=sys.executable,env={k:os.environ[k] for k in ('REVIT_DIRECT_CONFIG',) if k in os.environ},args=[str(Path(__file__).parent/'server/direct.py')])) as (r,w),ClientSession(r,w) as s:
        await s.initialize()
        print([t.name for t in (await s.list_tools()).tools],flush=True)
        while True:
            line=await asyncio.to_thread(sys.stdin.readline)
            if not line or line.strip()=='exit':break
            try:
                name,args=json.loads(line)
                res=await s.call_tool(name,args)
                print([i.text for i in res.content],flush=True)
            except Exception as err: print(type(err).__name__,flush=True)
asyncio.run(run())
