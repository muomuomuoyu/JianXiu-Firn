"""Exercise capture-lock checks against throwaway files, never against a running editor."""
import ast,ctypes,ctypes.wintypes as wt,json,tempfile,time
from pathlib import Path
import jx_focus,jx_live
D=Path(__file__).resolve().parent
assert D==jx_live.D==jx_focus.D
for script in [*D.glob('firn_*.py'),D/'jx_focus.py',D/'jx_live.py']:
    ast.parse(script.read_text('utf-8-sig'))
with tempfile.TemporaryDirectory(dir=D/'bench/temp') as tmp:
    jx_live.D=Path(tmp)
    path=Path(tmp)/'Lab/Temp/UnityLockfile'
    path.parent.mkdir(parents=True)
    path.write_bytes(b'untouched')
    start=path.stat().st_mtime_ns-1
    jx_live.retire_batch_lock(start)
    assert path.read_bytes()==b'untouched'
    path.write_bytes(b'')
    jx_live.retire_batch_lock(path.stat().st_mtime_ns)
    assert path.is_file()
    win=ctypes.WinDLL('kernel32',use_last_error=True)
    create=win.CreateFileW
    create.restype=wt.HANDLE
    create.argtypes=(wt.LPCWSTR,wt.DWORD,wt.DWORD,wt.LPVOID,wt.DWORD,wt.DWORD,wt.HANDLE)
    handle=create(str(path),0x80000000,0,None,3,0,None)
    assert handle not in (0,None,ctypes.c_void_p(-1).value)
    try:
        jx_live.retire_batch_lock(start)
        assert path.is_file()
    finally:win.CloseHandle(wt.HANDLE(handle))
    jx_live.retire_batch_lock(start)
    assert not path.exists()
    jx_live.D=D
print('4 isolated lock cases OK, scripts parse')
