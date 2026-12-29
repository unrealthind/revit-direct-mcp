import socket,json,sys,re,threading
from mcp.server.fastmcp import FastMCP
import bridge_client as bc
mcp=FastMCP('Revit Direct 2025')
from endpoint import HOST, PORT
peer=(HOST,PORT)
conn=None
lock=threading.RLock()
import catalog as cat
from snapshots import Snapshots
snapshots=Snapshots()
from pydantic import StrictBool
from d3ops import extra
session={'model_open','model_new','model_close'}
reads=sorted(set(cat.READ_ACTIONS)-session-{'cancel'})
ops=sorted(set(cat.EDIT_OPS)|set(extra))
commands={**cat.READ_ACTIONS,**cat.EDIT_OPS,**extra,**cat.WORKSHARE_ACTIONS}
@mcp.tool()
def pair_revit():
    """Call once after Pair Agent on the Revit ribbon, with the dialog closed."""
    global conn
    with lock:
        conn=None
        with socket.create_connection(peer,timeout=6) as sock:
            sock.sendall(b'{"method":"pair_direct"}\n')
            with sock.makefile('rb') as stream:
                data=json.loads(stream.readline(4096))
        if data.get('direct')!='D4' or data.get('ok') is not True or data.get('protocol')!=4 or data.get('revit')!='2025' or not re.fullmatch('[0-9A-F]{64}',data.get('token','')):
            raise ValueError('No valid pairing. Click Pair Agent in Revit 2025, then close the dialog.')
        conn=bc.Connection(peer[1],data['token'],int(data['pid']),4,'2025')
        snapshots.history.clear()
        return {'paired':True,'pid':conn.pid}
def send(method,params):
    if method=='get_operation_status':
        target=conn
        if target is None: raise ValueError('Not paired')
        return bc.call(method,params,connection=target,timeout=8)
    with lock:
        if conn is None: raise ValueError('Not paired')
        try:
            return bc.call(method,params,connection=conn,timeout=90)
        except bc.BridgeError as err:
            if method not in bc.WRITE_METHODS or not params.get('operation_id'): raise
            op=params['operation_id']
            # Check once on the same paired process. Never replay a write.
            try:
                receipt=bc.call('get_operation_status',{'operation_id':op},connection=conn,timeout=8)
                if not isinstance(receipt,dict) or receipt.get('operationId')!=op:
                    raise ValueError('Mismatched operation receipt')
                status=receipt.get('phase') or receipt.get('state','unknown')
            except Exception:
                status='unavailable'
            raise bc.BridgeError(f'{err} D4 read-only receipt check: {op} on PID {conn.pid}: {status}. No replay. Inspect the receipt and target before continuing.',op,conn.pid) from None
@mcp.tool()
def revit_read(action:str='ping',params:dict|None=None):
    """Read current document; use help to see allowed commands."""
    if action=='help':return {'reads':reads,'edits':ops}
    if action not in reads:raise ValueError('Unsupported read')
    if action=='view_snapshot':
        with lock:
            request=snapshots.validate(params or {})
            return snapshots.receive(params,send(action,request))
    return send(action,params or {})
@mcp.tool()
def revit_edit(document_id:str,operation_id:str,operations:list[dict],dry_run:StrictBool=True,units:str='mm'):
    """Requires local Allow Editing and explicit target from ping. Defaults to dry run."""
    if not document_id.strip() or not operation_id.strip() or not 1<=len(operations)<=500 or any(o.get('op') not in ops for o in operations):raise ValueError('Invalid target or operation')
    if type(dry_run)!=bool or units not in ('mm','cm','m','ft','in'):raise ValueError('Use explicit boolean dry_run and supported units')
    for o in operations:
        if o['op'] in ('save','save_as') and (len(operations)!=1 or o.get('overwrite',False) is not False):raise ValueError('Save separately; no overwrite')
    return send('edit',dict(document_id=document_id,operation_id=operation_id,operations=operations,dry_run=dry_run,units=units))
@mcp.tool()
def revit_catalog(query:str='',exact:bool=False):
    """Discover commands locally. Exact name returns parameter documentation. Use revit_read list_actions for installed commands."""
    if exact:
        desc,params=commands[query]
        return dict(name=query,description=desc,parameters=params,tool='revit_edit' if query in ops else 'revit_session' if query in session else 'revit_workshare' if query in cat.WORKSHARE_ACTIONS else 'revit_read')
    return {kind:sorted(k for k in group if query.lower() in k.lower()) for kind,group in [('reads',reads),('operations',ops),('session',session),('workshare',cat.WORKSHARE_ACTIONS)]}
@mcp.tool()
def revit_session(action:str,params:dict,confirm:StrictBool=False):
    """Explicit session operation: model_open, model_new or model_close. No discard. Verify via list_documents before retrying."""
    if action not in session or confirm is not True or params.get('discard_changes',False) is not False:raise ValueError('Confirm session action; no discard')
    return send(action,params)
@mcp.tool()
def revit_workshare(action:str,document_id:str,operation_id:str,params:dict,confirm:StrictBool=False):
    """Non-preview worksharing only with explicit approval. Check receipt if interrupted."""
    if action not in cat.WORKSHARE_ACTIONS or confirm is not True or not document_id.strip() or not operation_id.strip():raise ValueError('Explicit worksharing confirmation and IDs required')
    return send(action,dict(params,document_id=document_id,operation_id=operation_id,confirm=True))

def expand(steps):
    result=[];budget=2000000
    def resolve(x,row):
        nonlocal budget
        budget-=1
        if budget<0:raise ValueError('Routine too large')
        if isinstance(x,dict):
            if set(x)=={'$field'}:return row[x['$field']]
            return {k:resolve(v,row) for k,v in x.items()}
        if isinstance(x,list):return [resolve(v,row) for v in x]
        return x
    for step in steps:
        if 'op' in step: rows=[{}];template=step
        elif set(step)=={'rows','template'}: rows=step['rows'];template=step['template']
        else:raise ValueError('Expected operation or rows/template')
        if not isinstance(rows,list) or not rows or not isinstance(template,dict) or len(rows)+len(result)>500:raise ValueError('Invalid routine or batch size')
        for row in rows:
            if not isinstance(row,dict):raise ValueError('Expected row object')
            op=resolve(template,row);budget-=len(json.dumps(op,allow_nan=False))
            if budget<0 or op.get('op') not in ops:raise ValueError('Invalid operation or size')
            result.append(op)
    if not result:raise ValueError('Empty routine')
    return result
@mcp.tool()
def revit_routine(document_id:str,operation_id:str,steps:list[dict],dry_run:StrictBool=True,units:str='mm'):
    """Compose a new Revit routine at runtime. Steps: registered ops or {rows:[{x:1}],template:{op:'move',ids:[1],dx:{'$field':'x'}}}. One edit batch. File outputs occur after commit; not undoable."""
    return revit_edit(document_id,operation_id,expand(steps),dry_run,units)
if __name__=='__main__':mcp.run(transport='stdio')
