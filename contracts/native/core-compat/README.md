# Building the Iara overlay from a public Neo commit

The two native workflows use [jim8y/neo at d1c844f](https://github.com/jim8y/neo/tree/d1c844fc6b8981a1970668a6f590943e3ed33aba). That tree predates the UOV binding, parent-state block checks and required fee helpers used by this overlay. A checkout of the public commit alone cannot build the node. This directory makes the additional source inputs reviewable and reproducible without changing the Neo checkout or depending on its working tree.

## Prepare a clean build

Use Git, Python 3.12 or newer, the repository's .NET SDK, Rust 1.95.0 and a C11 compiler with 128-bit integer support. See [the SQIsign build notes](../../../docs/engineering/SQISIGN.md) for Windows compiler requirements and offline archives. Run from the account repository with a local Neo checkout containing the exact commit.

```bash
source_root="$(cd ../neo-native-core && pwd -P)"
work="$(mktemp -d)"
python3 -B contracts/native/core-compat/test_prepare.py --source "$source_root"
python3 contracts/native/core-compat/prepare.py --source "$source_root" --output "$work/core"
export NEOOS_NATIVE_CORE_SOURCE="$work/core"
./scripts/verify_repo.sh --profile native --contracts-only
```

The output is a new source tree containing `src/Neo/Targets/UovIsPkc.targets` and the upstream license. The solution builds `Neo.dll` and the native libraries through [the overlay project](../Neo.csproj). For a second run choose a fresh output path. To switch an existing integration over, point `NEOOS_NATIVE_CORE_SOURCE` at this export and remove any conflicting MSBuild overrides.

On Windows use the full directory name printed by the exporter. A shortened DOS path can prevent Roslyn from matching the upstream `tests/.editorconfig` to its source files. Both upstream editor configuration files travel with the source tree. Keep the native test project's own warning rules enabled.

## Scope and review

* [The core patch](iara.patch) supplies the larger transaction witness ceiling, validator lookup, parent-dependent import and retry rules, transaction VM-state persistence, required dynamic fees, the partial contract declaration, compatibility enum names and the UOV binding and build target. Configuration accepts only `HF_Iara` for the account upgrade. Account verification, registry, wallet signing and sponsorship remain in the existing overlay.
* [The test patch](tests.patch) checks the independent script ceilings and tests insufficient funds with a valid signed transaction. It adds the header, block and task-manager regression suites for missing parent state. The test project keeps its existing exclusions. Neither patch replaces the solution, adds a build flag or installs a new hardfork.
* [The Neo MIT license](LICENSE) covers the adapted Neo sources. The Rust library is built with `cargo build --release --locked` from [r3e-network/uov-is-pkc at 3e88bb7](https://github.com/r3e-network/uov-is-pkc/tree/3e88bb71457f446fac66a65e1e5c78a89c51b4d0). On Windows the target uses the MSVC-hosted toolchain: `UovIsPkcToolchain` defaults to `stable-x86_64-pc-windows-msvc`, cargo runs through `rustup run`, and `RUSTC` is pinned to that same toolchain's `rustc.exe`. A gnullvm-hosted DLL imports `libunwind.dll`, which .NET and Python cannot resolve on a clean host, and without `RUSTC` cargo picks a standalone `rustc` that appears earlier on `PATH`. The first build needs access to its source and package feeds. Exporting the core itself uses local Git objects only.

The script reads the pinned Git archive once, checks the patch digests, verifies each patch against the extracted sources and publishes the new directory only after both apply. Time and temporary space scale with the selected source and test trees. A missing commit, digest mismatch, rejected patch, source directory containing the destination, or existing destination fails the command. The checkout, its index and pre-existing outputs remain untouched.

When moving the public pin, review the source and test patches separately against the replacement commit. Remove any hunks supplied upstream, recompute the digests in [prepare.py](prepare.py), update the expected file lists in [test_prepare.py](test_prepare.py) and rerun both native workflows. Recheck forks before, at and after activation, including delayed parent state. These patches are local integration material, with no claim of upstream adoption or public activation.
