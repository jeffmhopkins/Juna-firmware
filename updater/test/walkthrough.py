"""Drives JunaUpdater.exe itself on Windows, by its buttons, against fake_yuna.py. Run as administrator on a throwaway machine:
it changes USB drivers. e2e.py <folder for screenshots>"""
import os, subprocess, sys, threading, time
from pywinauto import Application, Desktop
from PIL import ImageGrab
sys.path.insert(0, os.path.dirname(__file__))
from fake_yuna import Yuna
here = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); shots = sys.argv[1]; os.makedirs(shots, exist_ok=True)
fw = {n: open(os.path.join(here, 'firmware', n + '.bin'), 'rb').read() for n in ('juna', 'juna-babble', 'yuna-1.0.0-rebuilt')}
yuna, juna, babble = fw['yuna-1.0.0-rebuilt'], fw['juna'], fw['juna-babble']
USBIP = r'C:\Program Files\USBip\usbip.exe'
folder = os.path.join(os.path.expanduser('~'), 'Documents', 'Juna')
bad = []
def check(ok, what): print(('ok   ' if ok else 'FAIL ') + what, flush=True); ok or bad.append(what)

def other_driver():
    """Leaves the loader as a program with a driver of its own would: another setup class, and not our interface."""
    import ctypes, winreg; from ctypes import wintypes as t
    class D(ctypes.Structure): _fields_ = [('n', t.DWORD), ('cls', ctypes.c_byte * 16), ('inst', t.DWORD), ('r', ctypes.c_void_p)]
    s = ctypes.WinDLL('setupapi', use_last_error=True); s.SetupDiCreateDeviceInfoList.restype = ctypes.c_void_p; id_ = 'USB\\VID_0483&PID_DF11\\' + y.loader_serial
    h = ctypes.c_void_p(s.SetupDiCreateDeviceInfoList(None, None)); d = D(); d.n = ctypes.sizeof(D); s.SetupDiOpenDeviceInfoW(h, id_, None, 0, ctypes.byref(d))
    g = ('{36FC9E60-C465-11CF-8056-444553540000}\0').encode('utf-16le'); check(s.SetupDiSetDeviceRegistryPropertyW(h, ctypes.byref(d), 8, g, len(g)), 'test set-up: other class')
    with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, 'SYSTEM\\CurrentControlSet\\Enum\\' + id_ + '\\Device Parameters', 0, winreg.KEY_ALL_ACCESS) as k: winreg.DeleteValue(k, 'DeviceInterfaceGUIDs')

y = Yuna(yuna); card = bytes(y.disk)
def attacher():                                      # the cable: whenever she is there and not attached, attach her
    while True:
        if y.mode and not y.sock: subprocess.run([USBIP, 'attach', '-r', '127.0.0.1', '-b', '1-1'], capture_output=True)
        time.sleep(.4)
threading.Thread(target=attacher, daemon=True).start()

import ctypes, ctypes.wintypes as wt, win32com.client
win32com.client.Dispatch('Shell.Application').MinimizeAll(); time.sleep(1.5)
app = Application(backend='uia').start(os.path.join(here, 'JunaUpdater.exe'))
w = app.window(title='Juna Updater', control_type='Window'); w.wait('visible', 30)
def c(i): return w.child_window(auto_id=i)
def shot(n): w.set_focus(); time.sleep(.4); ImageGrab.grab(w.rectangle().__class__ and tuple(getattr(w.rectangle(), k) for k in ('left', 'top', 'right', 'bottom'))).quantize(48).save(os.path.join(shots, n + '.png'), optimize=True)
def text(i): return c(i).window_text()
def details(): return c('log').iface_value.CurrentValue
def wait(f, s, what):
    t = time.time()
    while time.time() - t < s:
        try:
            if f(): return True
        except Exception: pass
        time.sleep(.3)
    print('TIMEOUT', what, '| step:', text('step'), '| log:', details(), '| yuna:', y.log, y.errors, flush=True); bad.append('timeout ' + what); return False
def finish(what, s=240): return wait(lambda: c('update').is_enabled(), s, what)
def go(button, what, says, s=240):
    c(button).click(); time.sleep(1); finish(what, s); check(says in text('step'), f'{what}: {text("step")!r}')
def backups(): return [f for f in os.listdir(folder) if f.endswith('.bin')] if os.path.isdir(folder) else []


def pic(n, win=None):
    win = win or w; win.set_focus(); time.sleep(.5); r = wt.RECT()
    ctypes.windll.dwmapi.DwmGetWindowAttribute(wt.HWND(win.wrapper_object().handle), 9, ctypes.byref(r), ctypes.sizeof(r))
    ImageGrab.grab((r.left, r.top, r.right, r.bottom)).quantize(128).save(os.path.join(shots, n + '.png'), optimize=True)
def say(s, what, t=120): return wait(lambda: s in text('step'), t, what)
time.sleep(2); pic('01-open')
c('backup').click(); say('Waiting for Yuna', 'waiting'); pic('02-waiting')
y.slow = .012; y.plug()
for i in range(400):
    if 'Windows needs' in text('step'): pic('03-driver'); break
    time.sleep(.05)
say('Backing up', 'backing up'); time.sleep(6); pic('04-backing-up'); y.slow = 0
finish('backup'); check('backup is saved' in text('step'), text('step')); pic('05-backed-up')
time.sleep(3); y.slow = .004; c('update').click(); say('Installing', 'installing'); y.slow = .02; pic('06-installing')
say('Checking', 'checking'); time.sleep(1.5); pic('07-checking'); y.slow = 0
finish('update'); check('is installed and checked' in text('step'), text('step')); pic('08-installed')
time.sleep(3); c('settings').click(); d = w.child_window(title='Start-up settings', control_type='Window'); wait(lambda: d.exists(), 60, 'settings'); pic('09-settings', d)
d.child_window(auto_id='Power-on', control_type='ComboBox').select('Muted'); d.child_window(auto_id='ok').click(); finish('saved'); pic('10-saved')
time.sleep(3); c('restore').click_input(); d = w.child_window(title='Restore', control_type='Window'); wait(lambda: d.exists(), 20, 'restore'); pic('11-restore', d); d.child_window(auto_id='no').click()
time.sleep(1); c('version').expand(); time.sleep(.7); r = w.rectangle(); ImageGrab.grab((r.left + 8, r.top, r.right - 8, r.bottom - 8)).quantize(128).save(os.path.join(shots, '12-versions.png'), optimize=True); c('version').collapse()
y.unplug(); y.deaf = True; time.sleep(1); y.plug(); time.sleep(4); c('update').click(); say('did not switch', 'boot', 90); pic('13-boot')
print(open(os.path.join(folder, 'updater-log.txt')).read())
print('walkthrough:', bad); app.kill(); os._exit(1 if bad else 0)
