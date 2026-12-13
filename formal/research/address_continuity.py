"""Public v1 wire constants for the offline address continuity comparison."""
import hashlib


def sha(data: bytes) -> bytes:
    return hashlib.sha256(data).digest()


def hash160(script: bytes) -> bytes:
    return hashlib.new("ripemd160", sha(script)).digest()


def target() -> bytes:
    """Native name and zero sender/checksum under the N3 creation convention."""
    return hash160(b"\x38\x0c\x14" + bytes(20) + b"\x10\x0c\x0cSmartAccount")


def proxy(account_id: bytes) -> bytes:
    """The only variable segment is the nonzero, wire-order 20-byte genesis ID."""
    if len(account_id) != 20 or not any(account_id):
        raise ValueError("Expected a nonzero 20-byte SmartAccount identifier")
    return (b"\x0c\x14" + account_id + b"\x12\xc0\x15\x0c\x06verify\x0c\x14"
            + target() + b"\x41" + sha(b"System.Contract.Call")[:4])


def address(script: bytes) -> str:
    """N3 Base58Check over the script hash. Version 0x35 is always nonzero."""
    alphabet = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz"
    payload = b"\x35" + hash160(script)
    number = int.from_bytes(payload + sha(sha(payload))[:4])
    digits = []
    while number:
        number, remainder = divmod(number, len(alphabet))
        digits.append(alphabet[remainder])
    return "".join(reversed(digits))
