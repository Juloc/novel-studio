"""The PC is shared: low priority, and how much main memory is free."""
import contextlib
import gc
import os
import sys
import threading


def lower_priority():
    if sys.platform == "win32":
        import ctypes
        kernel = ctypes.windll.kernel32
        kernel.GetCurrentProcess.restype = ctypes.c_void_p
        kernel.SetPriorityClass.argtypes = [ctypes.c_void_p, ctypes.c_uint32]
        kernel.SetPriorityClass(kernel.GetCurrentProcess(), 0x4000)  # below normal
    else:
        os.nice(10)


def trim():
    """Hands the pages this process holds in main memory back to the system (Windows; elsewhere nothing)."""
    if sys.platform != "win32":
        return
    import ctypes
    kernel, psapi = ctypes.windll.kernel32, ctypes.windll.psapi
    kernel.GetCurrentProcess.restype = ctypes.c_void_p
    psapi.EmptyWorkingSet.argtypes = [ctypes.c_void_p]
    psapi.EmptyWorkingSet(kernel.GetCurrentProcess())


@contextlib.contextmanager
def trimming(every=0.2):
    """Trims all the time while a model is read: the weights pass through main memory on their way to the card,
    and Windows would keep the pages of the read files in this process until the end."""
    end = threading.Event()

    def run():
        while not end.wait(every):
            trim()

    thread = threading.Thread(target=run, daemon=True)
    thread.start()
    try:
        yield
    finally:
        end.set()
        thread.join()
        gc.collect()
        trim()


def free_gb():
    """Free main memory in GB; a large number when the system does not tell."""
    if sys.platform == "win32":
        import ctypes

        class Status(ctypes.Structure):
            _fields_ = [("length", ctypes.c_uint32), ("load", ctypes.c_uint32)] + [
                (n, ctypes.c_uint64) for n in ("total", "available", "tp", "ap", "tv", "av", "ext")]

        status = Status()
        status.length = ctypes.sizeof(status)
        ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status))
        return status.available / 2**30
    try:
        with open("/proc/meminfo", encoding="ascii") as f:
            for line in f:
                if line.startswith("MemAvailable:"):
                    return int(line.split()[1]) / 2**20
    except OSError:
        pass
    return 1e9
