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
def shot(n): w.set_focus(); time.sleep(.4); ImageGrab.grab(w.rectangle().__class__ and tuple(getattr(w.rectangle(), k) for k in ('left', 'top', 'right', 'bottom'))).quantize(200).save(os.path.join(shots, n + '.png'), optimize=True)
def grab(d, n): r = d.rectangle(); ImageGrab.grab((r.left, r.top, r.right, r.bottom)).quantize(200).save(os.path.join(shots, n + '.png'), optimize=True)
def text(i): return c(i).window_text()
def details(): return ''.join(open(os.path.join(folder, 'updater-log.txt'), encoding='utf-8').readlines()[-25:]) if os.path.isdir(folder) else ''
def pick(i): c('version%d' % i).select()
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
w.type_keys('{DOWN}{DOWN}{DOWN}'); check(c('version0').is_selected(), 'the arrow keys go round the three versions only')
# 1. click first, plug in later; the whole first update from the running maker's firmware, driver setup included
c('update').click(); time.sleep(2); check('Waiting for Yuna' in text('step'), 'waits for the cable'); shot('2-waiting')
before = bytes(y.flash); t = time.time(); y.plug()
wait(lambda: 'Backing up' in text('step'), 200, 'backing up'); time.sleep(1); shot('3-backing-up')
wait(lambda: 'Installing' in text('step'), 200, 'installing'); shot('3-installing'); c('details').click(); check(c('log').exists(), 'details open'); shot('3-details'); c('details').click()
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
    grab(d, '5-settings')
    check(not d.child_window(auto_id='Babble').exists(), 'no Babble without Babble'); check(d.child_window(auto_id='Screen', control_type='ComboBox').selected_text() == 'String lights', 'default screen')
    for n in ('Screen', 'Vibrato', 'Vibrato speed', 'Glide', 'Glide style', 'Note tail', 'Clocked chord', 'Power-on'):
        b = d.child_window(auto_id=n, control_type='ComboBox'); b.set_focus(); time.sleep(.3); grab(d, '5-' + n.lower().replace(' ', '-'))
        check(len(d.child_window(auto_id='about').window_text()) > 20 and len(d.child_window(auto_id='choice').window_text()) > 10, 'explained: ' + n)
    d.child_window(auto_id='Screen', control_type='ComboBox').select('Scope'); d.child_window(auto_id='Power-on', control_type='ComboBox').select('Muted'); d.child_window(auto_id='Vibrato', control_type='ComboBox').select('24 cents')
    d.child_window(auto_id='ok').click(); finish('settings'); check('Saved.' in text('step'), 'settings: ' + text('step'))
    r = y.flash[0xE0000:0xE0040]; check(r[:4] == b'YST1' and r[8] == 3 and r[32:36] == b'JPR1' and r[40 + 1] == 180 and r[40 + 7] == 2, 'settings on the chip: ' + r.hex())
# 4. Babble, interrupted half way, then resumed with the BOOT button
pick(1); y.die_after = y.writes + 100
go('update', 'interrupted', 'BOOT button'); shot('6-interrupted'); y.die_after = None
c('update').click(); time.sleep(3); y.plug(boot=True); finish('resumed'); check(bytes(y.flash[:len(babble)]) == babble, 'resumed: ' + text('step'))
check(y.flash[0xE0000:0xE0040] == r, 'settings survive an interrupted install')
# 5. her serial port does not answer: BOOT help, then the button works; restore the first backup
y.unplug(); y.deaf = True; time.sleep(1); y.plug(); time.sleep(3)
c('restore').click_input(); d = w.child_window(title='Restore', control_type='Window'); wait(lambda: d.exists(), 20, 'restore window')
grab(d, '7-restore'); d.child_window(auto_id='ok').click()
wait(lambda: 'did not switch' in text('step'), 120, 'BOOT help'); shot('8-boot-help'); y.deaf = False; y.plug(boot=True)
finish('restore'); check('is back on Yuna' in text('step') and y.flash[:0xE0000] == before[:0xE0000], 'restore: ' + text('step'))
# 6. a file open on her card; cancelling
root = next((f'{l}:\\' for l in 'DEFGHIJ' if os.path.exists(f'{l}:\\IDLE.BIN')), None); wait(lambda: any(os.path.exists(f'{l}:\\IDLE.BIN') for l in 'DEFGHIJ'), 30, 'card drive')
root = next((f'{l}:\\' for l in 'DEFGHIJ' if os.path.exists(f'{l}:\\IDLE.BIN')), None); f = open(root + 'IDLE.BIN', 'rb') if root else None
c('backup').click(); d = w.child_window(title="Yuna's card is in use", control_type='Window'); check(wait(lambda: d.exists(), 60, 'card in use'), 'says the card is in use')
grab(d, '6-card-in-use'); f.close(); y.slow = .003; d.child_window(auto_id='ok').click(); wait(lambda: 'Backing up' in text('step'), 60, 'backing up only'); time.sleep(1.5); shot('6-backing-up'); y.slow = 0; finish('back up only'); check('backup is saved' in text('step'), 'back up only: ' + text('step')); shot('6-backed-up')
# 7. another program's driver on the loader (another device class, no interface of ours): replaced
y.plug(boot=True); time.sleep(6); other_driver(); c('backup').click(); finish('other driver'); check('backup is saved' in text('step'), 'replaces another driver: ' + text('step'))
wait(lambda: y.mode == 'run', 20, 'runs again'); time.sleep(3)
n = y.erases; y.slow = .01; pick(0); c('update').click(); wait(lambda: 'Backing up' in text('step'), 90, 'backing up'); c('cancel').click(); finish('cancel')
check('Cancelled' in text('step') and y.erases == n, 'cancel: ' + text('step')); check(wait(lambda: y.mode == 'run', 20, 'starts again'), 'starts again after cancel')
check(not y.errors, 'the chip saw nothing wrong: ' + str(y.errors)); check(app.is_process_running(), 'still running')
# 8. as an ordinary user, not an administrator: serial port, card and update mode are all reachable
y.slow = 0; app.kill(); time.sleep(2); y.disk[:] = card
time.sleep(1); y.plug(); time.sleep(4)
subprocess.run(['runas', '/trustlevel:0x20000', os.path.join(here, 'JunaUpdater.exe')]); time.sleep(4)
app = Application(backend='uia').connect(title='Juna Updater', timeout=30); w = app.window(title='Juna Updater', control_type='Window')
pick(0); c('update').click(); finish('ordinary user'); check('is installed and checked' in text('step') and 'reports the right version' in text('step'), 'ordinary user: ' + text('step')); print(details())
check(b'YUNA-UPDOFF' in y.disk, 'card reachable for an ordinary user')
# 9. display scaling: everything has to be as it is at 100 %, only larger, and fit the screen
app.kill(); y.unplug(); time.sleep(1)
def scaling(steps):
    """Moves the display's scaling as the Settings app does (DisplayConfigSetDeviceInfo, -4): steps from the recommended one."""
    import ctypes, struct; u = ctypes.windll.user32; n, m = ctypes.c_uint(), ctypes.c_uint(); u.GetDisplayConfigBufferSizes(2, ctypes.byref(n), ctypes.byref(m))
    ps, ms = ctypes.create_string_buffer(72 * n.value), ctypes.create_string_buffer(64 * m.value); u.QueryDisplayConfig(2, ctypes.byref(n), ps, ctypes.byref(m), ms, None)
    return u.DisplayConfigSetDeviceInfo(struct.pack('<iI12si', -4, 24, ps.raw[:12], steps))
subprocess.run(['powershell', '-c', 'Set-DisplayResolution -Width 1920 -Height 1080 -Force'])
def inside(o, what):
    """Every control lies inside its window, and the window on the screen."""
    r, s = o.rectangle(), ImageGrab.grab().size; out = [(k.element_info.automation_id, str(k.rectangle())) for k in o.descendants() if k.element_info.automation_id and k.is_visible() and (lambda q: q.left < r.left or q.top < r.top or q.right > r.right or q.bottom > r.bottom)(k.rectangle())]
    check(not out and r.left >= 0 and r.top >= 0 and r.bottom <= s[1] and r.right <= s[0], f'{what} fits: {r} of {s} {out}')
for steps, percent in (0, 100), (2, 150), (4, 200):
    print('scaling:', scaling(steps)); time.sleep(3); y.plug(); time.sleep(4)
    app = Application(backend='uia').start(os.path.join(here, 'JunaUpdater.exe')); w = app.window(title='Juna Updater', control_type='Window'); w.wait('visible', 30); time.sleep(3)
    shot(f'9-at-{percent}'); inside(w, f'window at {percent} %')
    if percent == 150: check(w.rectangle().width() > 1300, 'scaling works')
    c('restore').click_input(); d = w.child_window(title='Restore', control_type='Window')
    if wait(lambda: d.exists(), 20, 'restore window'): grab(d, f'9-at-{percent}-restore'); inside(d, f'restore at {percent} %'); d.child_window(auto_id='no').click()
    c('settings').click(); d = w.child_window(title='Start-up settings', control_type='Window')
    if wait(lambda: d.exists(), 120, 'settings window'): grab(d, f'9-at-{percent}-settings'); inside(d, f'settings at {percent} %'); d.child_window(auto_id='no').click()
    finish('settings closed'); check('not changed' in text('step'), 'settings closed without saving: ' + text('step')); app.kill(); y.unplug(); time.sleep(2)
print('e2e:', 'FAILED ' + str(bad) if bad else 'all passed'); app.kill(); y.unplug(); os._exit(1 if bad else 0)
