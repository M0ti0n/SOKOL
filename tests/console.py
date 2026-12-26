"""A real (invisible) console window for a program, so that the setup can be tested exactly as a person sees it: typed letters, hidden key."""
import ctypes, os, threading, time
from ctypes import wintypes as w

if os.name == "nt":
    k = ctypes.WinDLL("kernel32", use_last_error=True)

    class StartupInfoEx(ctypes.Structure):
        _fields_ = [("cb", w.DWORD), ("r", w.LPVOID), ("desktop", w.LPVOID), ("title", w.LPVOID), ("n", w.DWORD * 8), ("show", w.WORD), ("cb2", w.WORD), ("r2", w.LPVOID),
                    ("i", w.HANDLE), ("o", w.HANDLE), ("e", w.HANDLE), ("attributes", w.LPVOID)]

    class ProcessInfo(ctypes.Structure):
        _fields_ = [("process", w.HANDLE), ("thread", w.HANDLE), ("pid", w.DWORD), ("tid", w.DWORD)]

    k.CreatePseudoConsole.argtypes = [w.DWORD, w.HANDLE, w.HANDLE, w.DWORD, ctypes.POINTER(w.HANDLE)]
    k.CreatePseudoConsole.restype = ctypes.c_long
    k.InitializeProcThreadAttributeList.argtypes = [w.LPVOID, w.DWORD, w.DWORD, ctypes.POINTER(ctypes.c_size_t)]
    k.UpdateProcThreadAttribute.argtypes = [w.LPVOID, w.DWORD, ctypes.c_size_t, w.HANDLE, ctypes.c_size_t, w.LPVOID, w.LPVOID]
    k.CreateProcessW.argtypes = [w.LPCWSTR, w.LPWSTR, w.LPVOID, w.LPVOID, w.BOOL, w.DWORD, w.LPVOID, w.LPCWSTR, w.LPVOID, w.LPVOID]
    k.ReadFile.argtypes = k.WriteFile.argtypes = [w.HANDLE, w.LPVOID, w.DWORD, ctypes.POINTER(w.DWORD), w.LPVOID]
    k.CreatePipe.argtypes = [ctypes.POINTER(w.HANDLE), ctypes.POINTER(w.HANDLE), w.LPVOID, w.DWORD]
    k.WaitForSingleObject.argtypes = [w.HANDLE, w.DWORD]
    k.GetExitCodeProcess.argtypes = [w.HANDLE, ctypes.POINTER(w.DWORD)]
    k.ClosePseudoConsole.argtypes = [w.HANDLE]


class Screen:
    def __init__(self, command, code_page=None):
        self.text = ""
        i_read, self.i, self.o, o_write, self.pc = (w.HANDLE() for _ in range(5))
        k.CreatePipe(ctypes.byref(i_read), ctypes.byref(self.i), None, 0)
        k.CreatePipe(ctypes.byref(self.o), ctypes.byref(o_write), None, 0)
        r = k.CreatePseudoConsole(40 << 16 | 240, i_read, o_write, 0, ctypes.byref(self.pc))
        if r:
            raise OSError(f"CreatePseudoConsole {r:x}")
        size = ctypes.c_size_t()
        k.InitializeProcThreadAttributeList(None, 1, 0, ctypes.byref(size))
        self.list = ctypes.create_string_buffer(size.value)
        k.InitializeProcThreadAttributeList(self.list, 1, 0, ctypes.byref(size))
        k.UpdateProcThreadAttribute(self.list, 0, 0x20016, self.pc, ctypes.sizeof(w.HANDLE), None, None)
        s = StartupInfoEx()
        s.cb = ctypes.sizeof(s)
        s.attributes = ctypes.cast(self.list, w.LPVOID)
        s.n[7] = 0x100                             # its own standard handles, not ours
        self.p = ProcessInfo()
        if not k.CreateProcessW(None, ctypes.create_unicode_buffer(command), None, None, False, 0x80000, None, None, ctypes.byref(s), ctypes.byref(self.p)):
            raise ctypes.WinError(ctypes.get_last_error())
        threading.Thread(target=self.read, daemon=True).start()

    def read(self):
        b, n, rest = ctypes.create_string_buffer(65536), w.DWORD(), b""
        while k.ReadFile(self.o, b, 65536, ctypes.byref(n), None) and n.value:
            rest += b.raw[:n.value]
            self.text = rest.decode("utf-8", "replace")

    def type(self, s):
        b = (s + "\r").encode()
        n = w.DWORD()
        k.WriteFile(self.i, b, len(b), ctypes.byref(n), None)

    def wait(self, what, seconds=60):
        """waits for a text that comes after everything already waited for"""
        t = time.time()
        while what not in self.text[getattr(self, "at", 0):]:
            if time.time() - t > seconds:
                raise AssertionError(f"»{what}« did not appear. The screen: {self.text[-3000:]!r}")
            time.sleep(0.05)
        self.at = self.text.index(what, getattr(self, "at", 0)) + len(what)

    def end(self, seconds=90):
        k.WaitForSingleObject(self.p.process, seconds * 1000)
        c = w.DWORD()
        k.GetExitCodeProcess(self.p.process, ctypes.byref(c))
        time.sleep(0.5)
        k.ClosePseudoConsole(self.pc)
        return c.value
