# Protocol v12 promotion transaction

Status: prepared and **not applied**. The live tree remains frozen at protocol v11.

This operator transaction promotes the reviewed D9 connection-approval seam as one
rollback-capable unit. It changes the live gate/controller selection, protocol constant
and test pin, E1 schema/parser/layout/vector registry, A2 golden, reason registry, and
the A2/E1 history tails together. Every input is pinned to the reviewed live-v11 bytes;
the script never derives a new approved pin from the tree it is about to modify.

## Operator sequence

From the repository root, first prove that the exact predecessor is still present:

```sh
bash Tools/session/apply-v12-history.sh --check
```

The only activation command is:

```sh
bash Tools/session/apply-v12-history.sh --apply
```

Successful apply output is deliberately `pending-external-validation`, not complete.
Record its 64-hex `token`. The transaction has already re-run the A2 and E1 gates,
verified the exact fingerprints/golden/sentinel/history append, and checked the live
controller call direction. It also leaves a content-addressed journal under
`Artifacts/session/v12-promotion/<token>/` containing mode-preserving v11 backups.

While that token is pending, use Unity MCP on the Tarsiege-URP editor to wait for a
clean compile, inspect the Console, and run the focused connection-approval, frozen
session-content, repeated-session, and production-admission suites. Do not edit any
transaction target between apply and the decision.

If any compile, Console, or test condition fails, restore the exact v11 transaction:

```sh
bash Tools/session/apply-v12-history.sh --rollback <token>
```

If all external validation is green, seal the one-time journal:

```sh
bash Tools/session/apply-v12-history.sh --finalize <token>
```

Rollback accepts only exact preimages or postimages, so it can safely resume an
interrupted partial restore. Finalize accepts only exact postimages. Both refuse an
unknown byte, mode drift, a changed journal/backup, a wrong token, or an already
terminal journal.

## Fail-closed boundaries

The command has no root override or test escape hatch. It refuses filesystem-root,
root-child, proposal/model, symlink/reparse, hard-linked, missing, and digest-drifted
inputs. It also refuses reapplication/partial v12 state, a concurrent operator lock,
an existing pending journal, an unauthenticated pin/overlay manifest, any attempted
history rewrite, and any postcondition other than the exact reviewed v12 result.

Temporary models are exercised only through import-level unit-test hooks. They cannot
be selected from the production CLI.

## Frozen values

- predecessor: A2 `ecd1edf1bf541ac5`, 451 lines; E1 `c1476b95fa28e0c2`;
  golden SHA-256 `1d5a3098a6a8424db28e2cca888e59442c4c25b7ce37f83f8bbcb8435c56b8d7`;
- promoted: A2 `1520346cb6c3708c`, 451 lines; E1 `18c56576ac53447d`;
  golden SHA-256 `a7e27bdf21f5db614a82f2d979d9aeb6afacd29e78e3464b3adb23d97327fd98`;
- exact 34-byte sentinel:
  `34120102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f20`.

The authoritative per-file predecessor hashes are
`Tools/session/v12/live-v11-pins.tsv`; reviewed overlay hashes are
`Tools/session/v12/overlay-pins.sha256`. Their own SHA-256 values are embedded in the
operator engine, so replacing a manifest together with a drifted input is also a
refusal.

Reviewed activation pins:

- operator entrypoint: `7aa536d69c7ab073dad608357ed69fb5e32747f54e284bf6124356f2156202b7`;
- Python engine: `fbd5deb274c5b2a4cb4ffbeda1c5186dd93c8f0719b0970e0db2d430dfb12db9`;
- 68-input live-v11 manifest: `2ec1bd49a137a85fc159107e687b2513ee637ab2d8a9ddbecc9eaac376c0cc8e`;
- reviewed overlay manifest: `3cacb4a58ee859b2276016ab5eb1661a7405cd98f2028b1a91423fa9efe63af0`.
