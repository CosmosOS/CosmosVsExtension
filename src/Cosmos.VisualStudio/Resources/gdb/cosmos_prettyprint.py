# Pretty-printers for NativeAOT managed types in the Cosmos kernel, and a
# frame filter for the methods gdb knows little about.
#
# NativeAOT emits DWARF DW_TAG_class_type entries for managed types, so gdb
# already knows the field layout (String._stringLength, __Array<T>.m_Data, etc).
# These printers render those layouts as C# values rather than raw structs.

import os

import gdb
from gdb.FrameDecorator import FrameDecorator


def _read_utf16(addr, length):
    if length <= 0:
        return ""
    inferior = gdb.selected_inferior()
    raw = bytes(inferior.read_memory(addr, length * 2))
    try:
        return raw.decode("utf-16-le", errors="replace")
    except Exception:
        return "<undecodable>"


class StringPrinter:
    """System.String: render as a quoted UTF-16 literal."""

    def __init__(self, val):
        self.val = val

    def to_string(self):
        try:
            v = self.val.dereference() if self.val.type.code == gdb.TYPE_CODE_PTR else self.val
            length = int(v["_stringLength"])
            first_char_addr = int(v["_firstChar"].address)
            return _read_utf16(first_char_addr, length)
        except gdb.MemoryError:
            return "<unreadable string>"
        except Exception as e:
            return "<String: {}>".format(e)

    def display_hint(self):
        return "string"


class ArrayPrinter:
    """NativeAOT managed arrays: render Length + element iterator."""

    def __init__(self, val):
        self.val = val

    def _array(self):
        return self.val.dereference() if self.val.type.code == gdb.TYPE_CODE_PTR else self.val

    def to_string(self):
        try:
            n = int(self._array()["m_NumComponents"])
            return "Length = {}".format(n)
        except Exception:
            return "<array>"

    def children(self):
        try:
            arr = self._array()
            n = int(arr["m_NumComponents"])
            data = arr["m_Data"]
            for i in range(n):
                yield ("[{}]".format(i), data[i])
        except Exception:
            return

    def display_hint(self):
        return "array"


class ObjectPrinter:
    """System.Object: surface the MethodTable* address so users can chase types.

    A future iteration will resolve m_pEEType -> dynamic type name via a
    build-time address map and downcast accordingly.
    """

    def __init__(self, val):
        self.val = val

    def to_string(self):
        try:
            v = self.val.dereference() if self.val.type.code == gdb.TYPE_CODE_PTR else self.val
            mt = int(v["m_pEEType"])
            return "Object {{ MethodTable = 0x{:016x} }}".format(mt)
        except Exception:
            return "<Object>"


def _strip_ref_ptr(t):
    while t.code in (gdb.TYPE_CODE_REF, gdb.TYPE_CODE_PTR):
        t = t.target()
    return t


def cosmos_lookup(val):
    try:
        t = _strip_ref_ptr(val.type).unqualified()
    except Exception:
        return None
    name = t.name or ""
    if name == "String":
        return StringPrinter(val)
    if name == "Object":
        return ObjectPrinter(val)
    if name.startswith("__Array<"):
        return ArrayPrinter(val)
    return None


class KernelFrame(FrameDecorator):
    """What the debugger is told about a frame.

    A method without debug information has no scope of its own. gdb's MI then
    lists the variables of the enclosing file block, which in a kernel is every
    static field: 600 locals, each one a round trip for the Locals window.
    FrameDecorator stops at the function, so the frame has no locals instead.
    The line gdb finds for such a method is the last one of another method.

    A method of a package has the path of the machine that built the package.
    Visual Studio asks where that file is in a dialog at each new one, so a
    file that is not on this machine goes into the name of the frame instead.
    gdb looks for such a file by its name alone in the folder of the project,
    and takes the Kernel.cs there for the one of Cosmos.Kernel.System.
    """

    def __init__(self, base):
        super().__init__(base)
        frame = self.inferior_frame()
        sal = frame.find_sal()
        known = frame.function() is not None and sal.symtab is not None
        self.path = sal.symtab.fullname() if known else None
        self.source_line = sal.line if known else None
        self.on_disk = known and os.path.exists(self.path) and self.is_recorded_file(sal.symtab)

    def is_recorded_file(self, symtab):
        """Whether the file gdb found is the one the debug information names."""
        if os.path.exists(symtab.filename):
            return True
        # A relative name: gdb has put the folder of the compilation before it.
        return os.path.normcase(self.path).endswith(os.path.normcase(symtab.filename))

    def function(self):
        name = super().function()
        if self.path is None or self.on_disk:
            return name
        return "{} ({}:{})".format(name, os.path.basename(self.path), self.source_line)

    def filename(self):
        return self.path if self.on_disk else None

    def line(self):
        return self.source_line if self.on_disk else None


class KernelFrameFilter:
    """Puts KernelFrame around every frame, once -enable-frame-filters is sent."""

    name = "cosmos"
    enabled = True
    priority = 100

    def filter(self, frames):
        return map(KernelFrame, frames)


def register():
    gdb.pretty_printers.append(cosmos_lookup)
    gdb.frame_filters[KernelFrameFilter.name] = KernelFrameFilter()


register()
