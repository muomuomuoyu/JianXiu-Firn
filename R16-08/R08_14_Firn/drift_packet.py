"""Tiny Unity DX11 build/dispatch/readback of the shipped roof page layout."""
from full14 import D,free_mb,unity
from joint_memory import configure
from pathlib import Path
import subprocess,time,sys
def main():
    if free_mb()<4300 or (D/'Lab/Temp/UnityLockfile').exists():raise RuntimeError('No editor reserve')
    control='--fp32' in sys.argv
    log=D/'bench'/('drift-32.log' if control else 'drift-28.log')
    args=[str(unity),'-batchmode','-quit','-disableManagedDebugger','-force-d3d11','-job-worker-count','1','-maxShaderCompilerProcesses','1','-projectPath',str(D/'Lab'),'-logFile',str(log),'-executeMethod','JianXiu.Snow.SnowSolid.CheckRoofPackets14','-force-gfx-direct']
    if control:args+=['-jxNormal32']
    start=time.monotonic()
    with subprocess.Popen(configure(args),cwd=D) as editor:
        while editor.poll() is None:
            if free_mb()<2304 or time.monotonic()-start>130:
                editor.terminate()
                raise RuntimeError('Stopped only this packet probe for reserve')
            time.sleep(.25)
    s=log.read_text('utf8',errors='replace')
    errors=[x for x in s.splitlines() if 'ROOF_PACKET_' in x or 'error CS' in x or 'Exception:' in x or 'Shader error' in x or 'not set at kernel' in x]
    print(editor.returncode,errors[:10])
    assert editor.returncode==0 and errors==['ROOF_PACKET_PASS stride='+('32' if control else '28')+' fields=24']
if __name__=='__main__':main()
