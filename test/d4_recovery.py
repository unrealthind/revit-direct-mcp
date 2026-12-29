import sys,unittest
from pathlib import Path
from unittest.mock import patch
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'server'))
import direct as d
class Recovery(unittest.TestCase):
    def test_no_replay(self):
        with patch.object(d,'conn') as conn, patch.object(d.bc,'call') as call:
            conn.pid=1
            call.side_effect=[d.bc.BridgeError('interrupted'),TimeoutError()]
            with self.assertRaisesRegex(d.bc.BridgeError,'unavailable.*No replay'):
                d.send('edit',{'operation_id':'offline'})
            self.assertEqual([c.args[0] for c in call.call_args_list],['edit','get_operation_status'])
            self.assertEqual(call.call_args.args[1],{'operation_id':'offline'})
    def test_no_read_replay(self):
        with patch.object(d,'conn'), patch.object(d.bc,'call',side_effect=d.bc.BridgeError('busy')) as call:
            with self.assertRaises(d.bc.BridgeError):d.send('ping',{})
            self.assertEqual(call.call_count,1)
if __name__=='__main__':unittest.main()
