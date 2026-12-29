import sys,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'server'))
from endpoint import load,parse

class EndpointTests(unittest.TestCase):
    def test_local(self):
        self.assertEqual(load(None),('127.0.0.1',56742))
    def test_explicit(self):
        self.assertEqual(parse('100.64.0.1 100.64.0.2 59000'),('100.64.0.1',59000))
    def test_invalid(self):
        for value in ('','0.0.0.0','127.0.0.1 127.0.0.1 1234','100.64.0.1 100.64.0.1 1234','100.64.0.1 100.128.0.2 1234','100.64.0.1 100.64.0.2 65536','100.64.0.1 100.64.0.2 0','100.64.0.1 100.64.0.2 01234','100.64.0.1 100.64.0.2 1234 extra'):
            with self.subTest(value=value),self.assertRaises(ValueError):parse(value)
    def test_missing(self):
        with self.assertRaises(FileNotFoundError):load('nonexistent.settings')
    def test_encoding(self):
        for prefix in ('\ufeff','\u00a0','\x1c'):
            with self.assertRaises(ValueError):parse(prefix+'100.64.0.1 100.64.0.2 59000')
    def test_socket_targets(self):
        from unittest.mock import patch
        import direct,endpoint,bridge_client as bc,os
        expected=load(os.environ.get('REVIT_DIRECT_CONFIG'))
        self.assertEqual(direct.peer,expected)
        with patch.object(direct,'conn',None),patch('socket.create_connection',side_effect=OSError('offline')) as connect:
            with self.assertRaises(OSError):direct.pair_revit()
            target=bc.Connection(expected[1],'',1,4,'2025')
            with self.assertRaises(bc.BridgeError):bc.call('ping',connection=target)
            bc._send_cancel(target,'batch_read')
            self.assertEqual([item.args[0] for item in connect.call_args_list],[expected]*3)
