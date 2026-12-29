"""Offline unit tests, using a generated test image, not a live Revit capture."""
import unittest, sys, io, base64
from pathlib import Path
from PIL import Image
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'server'))
from snapshots import Snapshots

class TestImages(unittest.TestCase):
    def setUp(self):
        self.store=Snapshots()
        self.req=dict(document_id='unit',view_id=7)
        buffer=io.BytesIO()
        Image.new('RGB',(128,96),'white').save(buffer,'PNG')
        self.input=buffer.getvalue()
        self.data=dict(documentId='unit',viewId='7',png=base64.b64encode(self.input).decode())
    def test_pixels(self):
        first=self.store.receive(self.req,self.data)
        self.assertNotIn('png',first)
        with Image.open(first['imagePath']) as out, Image.open(io.BytesIO(self.input)) as orig:
            self.assertEqual(out.tobytes(),orig.convert('RGBA').tobytes())
        print(first['pixels'],first['imagePath'])
        q=dict(self.req,compare_to=first['snapshotId'])
        self.assertIsNone(self.store.receive(q,self.data)['changedBounds'])
        with Image.open(io.BytesIO(self.input)) as im:
            im=im.convert('RGBA'); pix=im.getpixel((30,20)); im.putpixel((30,20),(255-pix[0],*pix[1:])); buf=io.BytesIO(); im.save(buf,'PNG')
        changed=dict(self.data,png=base64.b64encode(buf.getvalue()).decode())
        self.assertEqual(self.store.receive(q,changed)['changedBounds'],(30,20,31,21))
        with self.assertRaises(ValueError): self.store.receive(dict(q,crop=[0,0,20,20]),self.data)
    def test_crop(self):
        self.assertEqual(self.store.receive(dict(self.req,crop=[10,20,75,75]),self.data)['pixels'],(65,55))
    def test_bad(self):
        for arg in [dict(view_id=8),dict(document_id='wrong'),dict(crop=[1,0,0,1]),dict(width_px=5000),dict(path='/'),dict(compare_to='bad')]:
            with self.subTest(arg=arg), self.assertRaises(ValueError):self.store.receive(dict(self.req,**arg),self.data)
        with self.assertRaises(ValueError):self.store.receive(self.req,dict(self.data,png='?'))
if __name__=='__main__':unittest.main()
