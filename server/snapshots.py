"""Local, bounded, private image sink. No caller-supplied paths."""
import base64, io, tempfile, uuid, re
from pathlib import Path
from PIL import Image, ImageChops

class Snapshots:
    def __init__(self):
        self.history = {}
        self.root = None

    def validate(self, args):
        if set(args)-{'document_id','view_id','width_px','compare_to','crop'}:
            raise ValueError('Unknown snapshot option')
        if not isinstance(args.get('document_id'),str) or not args['document_id'].strip():
            raise ValueError('Use document_id from ping')
        if 'view_id' in args and not re.fullmatch('[1-9][0-9]{0,18}',str(args['view_id'])):
            raise ValueError('Invalid view_id')
        width=args.get('width_px',2000)
        if type(width)!=int or not 512<=width<=4096: raise ValueError('Invalid width_px')
        if 'compare_to' in args and args['compare_to'] not in self.history: raise ValueError('Unknown snapshot ID')
        if 'crop' in args:
            c=args['crop']
            if not isinstance(c,list) or len(c)!=4 or any(type(x)!=int for x in c) or not (0<=c[0]<c[2] and 0<=c[1]<c[3]):
                raise ValueError('crop must be [left,top,right,bottom] in pixels')
        req={k:v for k,v in args.items() if k not in ('crop','compare_to')}
        if 'view_id' in req: req['view_id']=str(req['view_id'])
        return req

    def receive(self, args, reply):
        req=self.validate(args)
        if reply['documentId']!=req['document_id'] or ('view_id' in req and reply['viewId']!=req['view_id']):
            raise ValueError('Capture target mismatch')
        data=reply['png']
        if len(data)>22369624: raise ValueError('Oversize capture')
        raw=base64.b64decode(data,validate=True)
        if len(raw)>16777216: raise ValueError('Oversize capture')
        with Image.open(io.BytesIO(raw),formats=['PNG']) as im:
            if im.width*im.height>24000000 or max(im.size)>16384: raise ValueError('Reduce capture width')
            im.verify()
        with Image.open(io.BytesIO(raw),formats=['PNG']) as im:
            image=im.convert('RGBA')
        size=image.size
        if 'crop' in args:
            box=args['crop']
            if box[2]>image.width or box[3]>image.height: raise ValueError('Crop outside image')
            image=image.crop(tuple(box))
        key=(reply['documentId'],reply['viewId'],reply.get('scale'),size,args.get('crop'))
        diff=None
        if 'compare_to' in args:
            old,path=self.history[args['compare_to']]
            if key!=old: raise ValueError('Compare same document, view, scale, size and crop only')
            with Image.open(path) as before:
                bands=ImageChops.difference(before,image).split()
                diff=ImageChops.lighter(ImageChops.lighter(*bands[:2]),ImageChops.lighter(*bands[2:]))
        if not self.root: self.root=Path(tempfile.mkdtemp(prefix='revit-d4-'))
        sid=uuid.uuid4().hex
        path=self.root/(sid+'.png')
        image.save(path)
        result={k:v for k,v in reply.items() if k!='png'}
        result.update(snapshotId=sid,imagePath=str(path),pixels=image.size,fullPixels=size,crop=args.get('crop'))
        if diff is not None:
            out=self.root/(sid+'-difference.png')
            diff.save(out)
            result.update(differencePath=str(out),changedBounds=diff.getbbox(),comparedTo=args['compare_to'])
        self.history[sid]=(key,path)
        return result
