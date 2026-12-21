import json
from pathlib import Path
import subprocess
import sys
import time

request = json.loads(sys.stdin.readline())
mode = request['mode']
if mode == 'pass':
    print('true', flush=True)
elif mode == 'false':
    print('false', flush=True)
elif mode == 'malformed':
    print('not-json', flush=True)
elif mode == 'error':
    print('synthetic error', file=sys.stderr, flush=True)
    sys.exit(1)
elif mode == 'sleep':
    time.sleep(20)
    print('true', flush=True)
elif mode == 'tree':
    child = subprocess.Popen([sys.executable, '-c', 'import time; time.sleep(20)'])
    Path(request['pid_file']).write_text(str(child.pid), encoding='utf-8')
    time.sleep(20)
else:
    raise ValueError('unknown synthetic mode')
