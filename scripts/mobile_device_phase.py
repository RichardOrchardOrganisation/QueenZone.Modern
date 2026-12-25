"""Time a device setup command and terminate only its process group on a deadline."""
import json
import os
import signal
import subprocess
import sys
import time


def run(phase, timeout, command):
    started = time.monotonic()
    result = 1
    child = None

    def stop(signum, frame):
        nonlocal result
        result = 128 + signum
        raise SystemExit(result)

    for sig in (signal.SIGTERM, signal.SIGINT):
        signal.signal(sig, stop)
    try:
        child = subprocess.Popen(command, start_new_session=True)
        result = child.wait(timeout=timeout)
    except subprocess.TimeoutExpired:
        print(f"Device phase {phase} exceeded {timeout:g}s.", file=sys.stderr)
        result = 124
    except OSError as exc:
        print(f"Device phase {phase} could not start ({exc.errno}).", file=sys.stderr)
        result = 127
    finally:
        if child is not None and child.poll() is None:
            try:
                os.killpg(child.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            child.wait()
        print("device_phase=" + json.dumps({
            "phase": phase,
            "timeoutSeconds": timeout,
            "durationMs": round((time.monotonic() - started) * 1000),
            "exitCode": result,
        }), flush=True)
    return result


if __name__ == "__main__":
    sys.exit(run(sys.argv[1], float(sys.argv[2]), sys.argv[3:]))
