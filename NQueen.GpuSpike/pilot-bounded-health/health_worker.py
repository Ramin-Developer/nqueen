import json
import sys


def main():
    line = sys.stdin.readline()
    if not line:
        raise ValueError('missing health authorization')
    payload = json.loads(line)
    if not isinstance(payload, dict) or set(payload) != {'owner'}:
        raise ValueError('invalid health request')
    import health
    result = health.real_health(payload['owner'])
    if result is not True:
        raise ValueError('health not established')
    print(json.dumps(result), flush=True)


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:
        print('health worker stopped: ' + str(exc), file=sys.stderr, flush=True)
        sys.exit(1)
