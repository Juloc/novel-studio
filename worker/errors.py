"""The ways a task can end that are not a result."""


class Dropped(Exception):
    """The app no longer wants the task (410)."""


class Stopping(Exception):
    """The person stops the worker."""


class BadInput(Exception):
    """The task asks for something the worker cannot do."""


class OutOfCardMemory(Exception):
    """The graphics card is full."""
