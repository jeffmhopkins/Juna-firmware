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

shot('1-start')
# 1. click first, plug in later; the whole first update from the running maker's firmware, driver setup included
c('update').click(); time.sleep(2); check('Waiting for Yuna' in text('step'), 'waits for the cable'); shot('2-waiting')
before = bytes(y.flash); t = time.time(); y.plug()
wait(lambda: 'Installing' in text('step'), 200, 'installing'); shot('3-installing')
finish('first update'); print(f'took {time.time() - t:.0f} s'); shot('4-done')
check('Juna is installed and checked. She restarted and reports the right version.' in text('step'), 'first update: ' + text('step'))
check(bytes(y.flash[:len(juna)]) == juna and y.flash[0xE0000:] == before[0xE0000:], 'Juna on the chip, settings untouched')
check(len(backups()) == 1 and open(os.path.join(folder, backups()[0]), 'rb').read() == before[:0xE0000], 'backup is exact: ' + str(backups()))
check(b'YUNA-UPDOFF' in y.disk and b'YUNA    UPD' not in y.disk, 'YUNA.UPD set aside'); check('b' in y.log, 'switched over the serial port, without the button')
print(details())
# 2. nothing to do
go('update', 'again', 'already installed')
# 3. settings
c('settings').click()
d = w.child_window(title='Start-up settings', control_type='Window')
if wait(lambda: d.exists(), 120, 'settings window'):
    ImageGrab.grab().quantize(48).save(os.path.join(shots, '5-settings.png'))
    check(not d.child_window(auto_id='Babble').exists(), 'no Babble without Babble'); check(d.child_window(auto_id='Screen', control_type='ComboBox').selected_text() == 'String lights', 'default screen')
    d.child_window(auto_id='Screen', control_type='ComboBox').select('Scope'); d.child_window(auto_id='Power-on', control_type='ComboBox').select('Muted'); d.child_window(auto_id='Vibrato', control_type='ComboBox').select('24 cents')
    d.child_window(auto_id='ok').click(); finish('settings'); check('Saved.' in text('step'), 'settings: ' + text('step'))
    r = y.flash[0xE0000:0xE0040]; check(r[:4] == b'YST1' and r[8] == 3 and r[32:36] == b'JPR1' and r[40 + 1] == 180 and r[40 + 7] == 2, 'settings on the chip: ' + r.hex())
# 4. Babble, interrupted half way, then resumed with the BOOT button
c('version').select(1); y.die_after = y.writes + 100
go('update', 'interrupted', 'BOOT button'); shot('6-interrupted'); y.die_after = None
c('update').click(); time.sleep(3); y.plug(boot=True); finish('resumed'); check(bytes(y.flash[:len(babble)]) == babble, 'resumed: ' + text('step'))
check(y.flash[0xE0000:0xE0040] == r, 'settings survive an interrupted install')
# 5. her serial port does not answer: BOOT help, then the button works; restore the first backup
y.unplug(); y.deaf = True; time.sleep(1); y.plug(); time.sleep(3)
c('restore').click_input(); d = w.child_window(title='Restore', control_type='Window'); wait(lambda: d.exists(), 20, 'restore window')
ImageGrab.grab().quantize(48).save(os.path.join(shots, '7-restore.png')); d.child_window(auto_id='ok').click()
wait(lambda: 'did not switch' in text('step'), 120, 'BOOT help'); shot('8-boot-help'); y.deaf = False; y.plug(boot=True)
finish('restore'); check('is back on Yuna' in text('step') and y.flash[:0xE0000] == before[:0xE0000], 'restore: ' + text('step'))
# 6. a file open on her card; cancelling
root = next((f'{l}:\\' for l in 'DEFGHIJ' if os.path.exists(f'{l}:\\IDLE.BIN')), None); wait(lambda: any(os.path.exists(f'{l}:\\IDLE.BIN') for l in 'DEFGHIJ'), 30, 'card drive')
root = next((f'{l}:\\' for l in 'DEFGHIJ' if os.path.exists(f'{l}:\\IDLE.BIN')), None); f = open(root + 'IDLE.BIN', 'rb') if root else None
c('backup').click(); d = w.child_window(title="Yuna's card is in use", control_type='Window'); check(wait(lambda: d.exists(), 60, 'card in use'), 'says the card is in use')
f.close(); d.child_window(auto_id='ok').click(); finish('back up only'); check('backup is saved' in text('step'), 'back up only: ' + text('step'))
# 7. another program's driver on the loader (another device class, no interface of ours): replaced
y.plug(boot=True); time.sleep(6); other_driver(); c('backup').click(); finish('other driver'); check('backup is saved' in text('step'), 'replaces another driver: ' + text('step'))
wait(lambda: y.mode == 'run', 20, 'runs again'); time.sleep(3)
n = y.erases; y.slow = .01; c('version').select(0); c('update').click(); wait(lambda: 'Backing up' in text('step'), 90, 'backing up'); c('cancel').click(); finish('cancel')
check('Cancelled' in text('step') and y.erases == n, 'cancel: ' + text('step')); check(wait(lambda: y.mode == 'run', 20, 'starts again'), 'starts again after cancel')
check(not y.errors, 'the chip saw nothing wrong: ' + str(y.errors)); check(app.is_process_running(), 'still running')
# 8. as an ordinary user, not an administrator: serial port, card and update mode are all reachable
y.slow = 0; app.kill(); time.sleep(2); y.disk[:] = card
time.sleep(1); y.plug(); time.sleep(4)
subprocess.run(['runas', '/trustlevel:0x20000', os.path.join(here, 'JunaUpdater.exe')]); time.sleep(4)
app = Application(backend='uia').connect(title='Juna Updater', timeout=30); w = app.window(title='Juna Updater', control_type='Window')
c('version').select(0); c('update').click(); finish('ordinary user'); check('is installed and checked' in text('step') and 'reports the right version' in text('step'), 'ordinary user: ' + text('step')); print(details())
check(b'YUNA-UPDOFF' in y.disk, 'card reachable for an ordinary user')
print('e2e:', 'FAILED ' + str(bad) if bad else 'all passed'); app.kill(); y.unplug(); os._exit(1 if bad else 0)
