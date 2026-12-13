From Coq Require Import Bool.Bool Lists.List Arith.PeanoNat NArith.NArith Lia.
Require Import SmartAccountWitnessFirst.
Import ListNotations.
Local Open Scope N_scope.

(* An unsigned field uses exactly width bytes, most significant byte first. *)
Fixpoint put_be (width : nat) (x : N) : list N :=
  match width with
  | O => []
  | S k => put_be k (x / 256) ++ [x mod 256]
  end.

Definition get_be (bs : list N) : N :=
  fold_left (fun n b => 256 * n + b) bs 0.

Definition fits (width : nat) (x : N) : Prop := x < 256 ^ N.of_nat width.

Lemma be_width :
  forall w x, length (put_be w x) = w.
Proof.
  induction w; intro x; [reflexivity|].
  cbn [put_be]. rewrite app_length, IHw. simpl. lia.
Qed.
Print Assumptions be_width.

Lemma be_digits :
  forall w x, Forall (fun b => b < 256) (put_be w x).
Proof.
  induction w; intro x; cbn [put_be]; [constructor|].
  apply Forall_app. split; [apply IHw|].
  constructor; [apply N.mod_lt; discriminate | constructor].
Qed.
Print Assumptions be_digits.

Theorem big_endian_roundtrip :
  forall width x, fits width x -> get_be (put_be width x) = x.
Proof.
  unfold fits, get_be. induction width as [|w IH]; intros x Bound.
  - simpl in *. lia.
  - rewrite Nat2N.inj_succ, N.pow_succ_r in Bound by lia.
    cbn [put_be]. rewrite fold_left_app, IH by (apply N.Div0.div_lt_upper_bound; exact Bound).
    change (256 * (x / 256) + x mod 256 = x).
    symmetry. apply N.div_mod. discriminate.
Qed.
Print Assumptions big_endian_roundtrip.

(* Address bytes are interpreted in wire order, not reversed for display. *)
Definition counters (ep gen se : N) := put_be 8 ep ++ put_be 8 gen ++ put_be 8 se.

Definition active_bytes (s : session_key) : list N :=
  1 :: N.of_nat (sess_scope_mode s) ::
  (put_be 4 (sess_valid_until s) ++ put_be 20 (sess_allowed_contract s) ++
   put_be 8 (sess_max_fee s) ++ counters (sess_epoch s) (sess_gen s) (sess_session_epoch s)).

Definition encode_slot (slot : session_slot) : option (list N) :=
  match slot with
  | SlotEmpty => None
  | SlotTombstone ep gen se => Some (0 :: counters ep gen se)
  | SlotActive s => Some (active_bytes s)
  end.

Definition counters_fit (ep gen se : N) := fits 8 ep /\ fits 8 gen /\ fits 8 se.

Definition canonical_slot (slot : session_slot) : Prop :=
  match slot with
  | SlotEmpty => True
  | SlotTombstone ep gen se => counters_fit ep gen se
  | SlotActive s =>
      (sess_scope_mode s = SESSION_DIRECT \/ sess_scope_mode s = SESSION_GUARD) /\
      fits 4 (sess_valid_until s) /\
      sess_allowed_contract s <> 0 /\ fits 20 (sess_allowed_contract s) /\
      sess_max_fee s <> 0 /\ fits 8 (sess_max_fee s) /\
      sess_epoch s <> 0 /\ counters_fit (sess_epoch s) (sess_gen s) (sess_session_epoch s)
  end.

Definition field (bs : list N) (offset width : nat) :=
  get_be (firstn width (skipn offset bs)).

Definition active_fields (bs : list N) : session_key :=
  SessionKey (N.to_nat (nth 1 bs 0)) (field bs 2 4) (field bs 6 20)
    (field bs 26 8) (field bs 34 8) (field bs 42 8) (field bs 50 8).

Definition active_valid (s : session_key) : bool :=
  (Nat.eqb (sess_scope_mode s) SESSION_DIRECT || Nat.eqb (sess_scope_mode s) SESSION_GUARD) &&
  negb (N.eqb (sess_allowed_contract s) 0) && negb (N.eqb (sess_max_fee s) 0) &&
  negb (N.eqb (sess_epoch s) 0).

(* None at the input is absent storage. None at the output is a format error. *)
Definition decode_slot (raw : option (list N)) : option session_slot :=
  match raw with
  | None => Some SlotEmpty
  | Some bs =>
      if Nat.eqb (length bs) 25 && N.eqb (hd 0 bs) 0 then
        Some (SlotTombstone (field bs 1 8) (field bs 9 8) (field bs 17 8))
      else if Nat.eqb (length bs) 58 && N.eqb (hd 0 bs) 1 then
        let s := active_fields bs in
        if active_valid s then Some (SlotActive s) else None
      else None
  end.

Lemma active_layout :
  forall s, canonical_slot (SlotActive s) -> active_fields (active_bytes s) = s.
Proof.
  intros [scope height addr fee ep gen se] H.
  cbn [canonical_slot sess_scope_mode sess_valid_until sess_allowed_contract
       sess_max_fee sess_epoch sess_gen sess_session_epoch] in H.
  destruct H as [_ [Height [_ [Addr [_ [Fee [_ [Ep [Gen Se]]]]]]]]].
  change (SessionKey (N.to_nat (N.of_nat scope))
    (get_be (put_be 4 height)) (get_be (put_be 20 addr))
    (get_be (put_be 8 fee)) (get_be (put_be 8 ep)) (get_be (put_be 8 gen))
    (get_be (put_be 8 se)) = SessionKey scope height addr fee ep gen se).
  rewrite Nat2N.id. repeat rewrite big_endian_roundtrip by assumption. reflexivity.
Qed.
Print Assumptions active_layout.

Theorem decode_encoded_slot :
  forall slot, canonical_slot slot -> decode_slot (encode_slot slot) = Some slot.
Proof.
  intros [|ep gen se|s] H; [reflexivity| |].
  - destruct H as [Ep [Gen Se]].
    change (Some (SlotTombstone (get_be (put_be 8 ep)) (get_be (put_be 8 gen))
                               (get_be (put_be 8 se))) = Some (SlotTombstone ep gen se)).
    repeat rewrite big_endian_roundtrip by assumption. reflexivity.
  - change ((if active_valid (active_fields (active_bytes s))
             then Some (SlotActive (active_fields (active_bytes s))) else None) = Some (SlotActive s)).
    rewrite active_layout by exact H.
    destruct H as [Scope [_ [Addr [_ [Fee [_ [Ep _]]]]]]].
    unfold active_valid. apply N.eqb_neq in Addr, Fee, Ep.
    rewrite Addr, Fee, Ep. destruct Scope as [E|E]; rewrite E; reflexivity.
Qed.
Print Assumptions decode_encoded_slot.

(* Recover just the generation check and the revoked flag from the old slot.
   The absent case agrees with the short-circuited TryRead branch. *)
Definition slot_flags (c : account_control) (slot : session_slot) : bool * bool :=
  let current ep gen se :=
    N.eqb ep (epoch c) && N.eqb gen (roster_gen c) && N.eqb se (session_epoch c) in
  match slot with
  | SlotEmpty => (false, false)
  | SlotTombstone ep gen se => (current ep gen se, true)
  | SlotActive s => (current (sess_epoch s) (sess_gen s) (sess_session_epoch s), false)
  end.

Definition wire_flags (c : account_control) (raw : option (list N)) :=
  option_map (slot_flags c) (decode_slot raw).

Theorem current_slot_requires_all_counters :
  forall c s, canonical_slot (SlotActive s) ->
    (wire_flags c (encode_slot (SlotActive s)) = Some (true, false) <->
     sess_epoch s = epoch c /\ sess_gen s = roster_gen c /\ sess_session_epoch s = session_epoch c).
Proof.
  intros c s Valid. unfold wire_flags. rewrite decode_encoded_slot by exact Valid.
  cbn [option_map slot_flags]. split.
  - intro Eq. injection Eq as E. repeat rewrite andb_true_iff in E.
    repeat rewrite N.eqb_eq in E. tauto.
  - intros [A [B C]]. rewrite A, B, C, !N.eqb_refl. reflexivity.
Qed.
Print Assumptions current_slot_requires_all_counters.

Definition grant_from_wire (c : account_control) raw signed scope until contract fee :=
  match wire_flags c raw with
  | None => None
  | Some (blocked, _) =>
      option_map SlotActive (grant_session c signed blocked scope until contract fee)
  end.

Theorem slot_guard_refines_grant :
  forall c slot signed scope until contract fee,
    canonical_slot slot ->
    grant_from_wire c (encode_slot slot) signed scope until contract fee =
    grant_session_slot c slot signed scope until contract fee.
Proof.
  intros c slot signed scope until contract fee Valid.
  unfold grant_from_wire, wire_flags. rewrite decode_encoded_slot by exact Valid.
  unfold grant_session_slot. destruct slot; cbn [option_map slot_flags]; unfold session_matches_current_gen;
    destruct (grant_session _ _ _ _ _ _ _); reflexivity.
Qed.
Print Assumptions slot_guard_refines_grant.

Definition revoke_from_wire (c : account_control) raw :=
  match wire_flags c raw with
  | Some (true, false) => encode_slot (SlotTombstone (epoch c) (roster_gen c) (session_epoch c))
  | _ => None
  end.

(* The core revoke_single_session is only the write. The surrounding C#
   entry point also checks that a full current record exists. *)
Theorem slot_guard_refines_revocation :
  forall c slot, canonical_slot slot ->
    revoke_from_wire c (encode_slot slot) =
      match slot with
      | SlotActive s =>
          if session_matches_current_gen c s then encode_slot (revoke_single_session c slot)
          else None
      | _ => None
      end.
Proof.
  intros c slot Valid. unfold revoke_from_wire, wire_flags.
  rewrite decode_encoded_slot by exact Valid.
  destruct slot as [|ep gen se|s]; cbn [option_map slot_flags]; [reflexivity| |].
  - destruct (_ && _)%bool; reflexivity.
  - unfold session_matches_current_gen. destruct (_ && _)%bool; reflexivity.
Qed.
Print Assumptions slot_guard_refines_revocation.

Theorem written_tombstone_blocks_current_generation :
  forall c slot signed scope until contract fee,
    counters_fit (epoch c) (roster_gen c) (session_epoch c) ->
    let raw := encode_slot (revoke_single_session c slot) in
    grant_from_wire c raw signed scope until contract fee = None /\
    revoke_from_wire c raw = None.
Proof.
  intros c slot signed scope until contract fee Fits raw. unfold raw.
  rewrite slot_guard_refines_grant, slot_guard_refines_revocation by exact Fits.
  unfold grant_session_slot, revoke_single_session, grant_session.
  rewrite !N.eqb_refl. now split.
Qed.
Print Assumptions written_tombstone_blocks_current_generation.

Definition checked_revoke_all (c : account_control) : option account_control :=
  if N.ltb (N.succ (session_epoch c)) (2 ^ 64)
  then Some (revoke_all_sessions c) else None.

Theorem checked_revoke_all_no_wrap :
  forall c, fits 8 (session_epoch c) ->
  (checked_revoke_all c = None <-> session_epoch c = 2 ^ 64 - 1) /\
  (forall next, checked_revoke_all c = Some next ->
    next = revoke_all_sessions c /\
    session_epoch c < session_epoch next /\ fits 8 (session_epoch next)).
Proof.
  intros c Range. change (session_epoch c < 2 ^ 64) in Range.
  unfold checked_revoke_all. destruct (N.ltb _ _) eqn:E.
  - apply N.ltb_lt in E. split.
    + split; [discriminate|lia].
    + intros next H. inversion H; subst. split; [reflexivity|].
      change (session_epoch c < N.succ (session_epoch c) /\ N.succ (session_epoch c) < 2 ^ 64).
      lia.
  - apply N.ltb_ge in E. split.
    + split; [intro; lia|reflexivity].
    + intros next H. discriminate.
Qed.
Print Assumptions checked_revoke_all_no_wrap.
