# Phase 2 Signal Protocol feasibility

## Decision

**No-go for an immediate production-ready web-and-Android integration using the official `libsignal` distribution.** The Android path has official client libraries, but Signal's repository does not document a supported browser build. Do not replace the current experimental scheme with a custom browser/WASM port and call it production-ready.

The backend may continue to relay opaque ciphertext and public client key material; it must not receive client private keys or decrypt message bodies. The existing experimental client encryption is not promoted to production use by this evaluation.

## Findings

- The Signal Protocol specifications include X3DH, PQXDH, Double Ratchet and Sesame; these are protocol components, not a drop-in cross-platform application.
- Signal's [`libsignal` repository](https://github.com/signalapp/libsignal) exposes Java, Swift and TypeScript libraries over Rust implementations. Its README says use outside Signal is unsupported and APIs may change without notice.
- The repository documents official Android artifacts (`org.signal:libsignal-android`). It also documents an NPM TypeScript package with native binaries for Windows, macOS and Debian-flavored Linux; it does not document a browser-compatible package. Signal Desktop's use of the TypeScript API does not establish support in an ordinary browser runtime.
- The repository is marked AGPL-3.0. A license and distribution review is required before adopting it.
- The [Signal specifications](https://signal.org/docs/) establish the protocol references, but protocol specifications do not certify this application's identity binding, key verification, multi-device behavior, recovery, storage, metadata exposure or implementation.

## Required before reopening the messaging implementation task

1. Select a maintained browser-compatible implementation that interoperates with the chosen Signal Protocol version, or explicitly change the supported web runtime. Do not create a bespoke cryptographic port.
2. Verify browser and Android interoperability with published test vectors and end-to-end tests, including identity changes, multi-device state, key rotation and recovery.
3. Complete threat modeling, dependency/license review, secure key-storage review and independent security review.
4. Keep production claims disabled until those checks pass. If no supported browser implementation is approved, keep messaging encryption out of the production-ready Phase 2 claim.

Sources: [Signal `libsignal` README](https://raw.githubusercontent.com/signalapp/libsignal/main/README.md), [Signal protocol specifications](https://signal.org/docs/).
