"""A single pinned target for pairing and every subsequent socket."""
import ipaddress
import os
from pathlib import Path


def parse(value):
    if any(c not in '0123456789. \t\r\n' for c in value):
        raise ValueError('Use plain ASCII settings without a BOM')
    host, agent, port = value.split()
    network = ipaddress.IPv4Network('100.64.0.0/10')
    if host == agent or any(ipaddress.IPv4Address(s) not in network for s in (host,agent)):
        raise ValueError('Expected distinct tailnet IPv4 addresses')
    if not port.isascii() or not port.isdecimal() or len(port)>5 or port.startswith('0') or not 1024<=int(port)<=65535:
        raise ValueError('Invalid port')
    return host, int(port)


def load(path):
    if path is None:
        return '127.0.0.1',56742
    return parse(Path(path).read_text(encoding='ascii'))


HOST, PORT = load(os.environ.get('REVIT_DIRECT_CONFIG'))
