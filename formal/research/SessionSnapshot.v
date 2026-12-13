(* Research only. These definitions do not replace the v1 wire codec. *)
From Coq Require Import Bool.Bool NArith.NArith Lia.
Require Import SmartAccountWitnessFirst SmartAccountSessionWire.
Local Open Scope N_scope.

Definition stamp (e r s : N) := e + r + s.

Lemma sum_fits :
  forall e r s, counters_fit e r s -> fits 9 (stamp e r s).
Proof.
  unfold counters_fit, fits, stamp. intros e r s [He [Hr Hs]].
  change (e < 18446744073709551616) in He.
  change (r < 18446744073709551616) in Hr.
  change (s < 18446744073709551616) in Hs.
  change (e + r + s < 4722366482869645213696). lia.
Qed.
Print Assumptions sum_fits.

Lemma sum_needs_more_than_eight_bytes :
  exists e r s, counters_fit e r s /\ ~ fits 8 (stamp e r s).
Proof.
  exists 18446744073709551615, 1, 0.
  unfold counters_fit, fits, stamp. vm_compute. intuition discriminate.
Qed.
Print Assumptions sum_needs_more_than_eight_bytes.

Lemma sum_roundtrip :
  forall e r s, counters_fit e r s ->
  get_be (put_be 9 (stamp e r s)) = stamp e r s.
Proof.
  intros. apply big_endian_roundtrip. apply sum_fits. assumption.
Qed.
Print Assumptions sum_roundtrip.

(* Merely sharing an account identifier is insufficient: this comparison
   assumes componentwise ordering along one monotone history. *)
Definition ordered (c : account_control) (e r s : N) :=
  e <= epoch c /\ r <= roster_gen c /\ s <= session_epoch c.

Definition current (c : account_control) (e r s : N) :=
  N.eqb (stamp e r s) (stamp (epoch c) (roster_gen c) (session_epoch c)).

Lemma ordered_sum_matches :
  forall c e r s, ordered c e r s ->
    current c e r s =
    (N.eqb e (epoch c) && N.eqb r (roster_gen c) && N.eqb s (session_epoch c))%bool.
Proof.
  unfold ordered, current, stamp. intros c e r s H.
  apply Bool.eq_true_iff_eq. rewrite !andb_true_iff, !N.eqb_eq. lia.
Qed.
Print Assumptions ordered_sum_matches.

Lemma active_equivalence :
  forall c sk, ordered c (sess_epoch sk) (sess_gen sk) (sess_session_epoch sk) ->
    current c (sess_epoch sk) (sess_gen sk) (sess_session_epoch sk) =
    session_matches_current_gen c sk.
Proof. intros. apply ordered_sum_matches. assumption. Qed.
Print Assumptions active_equivalence.

Definition ordered_slot c slot :=
  match slot with
  | SlotEmpty => True
  | SlotTombstone e r s => ordered c e r s
  | SlotActive sk => ordered c (sess_epoch sk) (sess_gen sk) (sess_session_epoch sk)
  end.

Definition compact_blocked c slot :=
  match slot with
  | SlotEmpty => false
  | SlotTombstone e r s => current c e r s
  | SlotActive sk => current c (sess_epoch sk) (sess_gen sk) (sess_session_epoch sk)
  end.

Theorem grant_equivalence :
  forall c slot signed sc vu ac mf, ordered_slot c slot ->
    option_map SlotActive (grant_session c signed (compact_blocked c slot) sc vu ac mf)
    = grant_session_slot c slot signed sc vu ac mf.
Proof.
  intros c slot signed sc vu ac mf H.
  unfold grant_session_slot. destruct slot as [|e r s|sk]; cbn [compact_blocked ordered_slot] in *.
  - reflexivity.
  - rewrite ordered_sum_matches by assumption. reflexivity.
  - rewrite active_equivalence by assumption. reflexivity.
Qed.
Print Assumptions grant_equivalence.

(* For a single shared key, compare only the physical slots still
   carrying a payload. Both designs have the same non-payload rows. *)
Theorem shared_storage_cutoff :
  forall base payload full, 37 < payload ->
    (base + 37 + payload < base + full * payload <-> 2 <= full).
Proof.
  intros base payload full H. split.
  - intro Hcost. destruct (N.lt_ge_cases full 2) as [Few|Many]; [|exact Many].
    assert (Cases : or (full = 0) (full = 1)) by lia. destruct Cases; subst; nia.
  - intro Many. nia.
Qed.
Print Assumptions shared_storage_cutoff.

(* Distinct new ML-DSA-65 keys. Released records leave a tombstone
   in both layouts. A missing cleanup still counts as a full row. *)
Theorem release_cutoff :
  forall full released,
   (10 * (2068 * full + 82 * released) <= 2105 * full + 2072 * released
    <-> 18575 * (full + released) <= 19827 * released).
Proof. intros. lia. Qed.
Print Assumptions release_cutoff.

(* At the same height, timestamp equality and the next millisecond yield
   different answers. No function of height alone can reproduce both. *)
Theorem height_cannot_encode_deadline :
  forall (by_height : N -> bool) (height deadline : N),
    ~ (by_height height = N.leb deadline deadline /\
       by_height height = N.leb (N.succ deadline) deadline).
Proof.
  intros f h d [At Later]. rewrite N.leb_refl in At.
  rewrite At in Later. symmetry in Later. apply N.leb_le in Later. lia.
Qed.
Print Assumptions height_cannot_encode_deadline.

(* Distinct new ML-DSA keys. Pending includes expired records waiting
   for the native PostPersist batch, not just still-readable records. *)
Theorem lease_ninety :
  forall issued pending,
    (10 * (82 * issued + 2124 * pending) <= 2105 * issued <->
     4248 * pending <= 257 * issued).
Proof. intros. lia. Qed.
Print Assumptions lease_ninety.

Theorem lease_ninety_five :
  forall issued pending,
    (20 * (82 * issued + 2124 * pending) <= 2105 * issued <->
     2832 * pending <= 31 * issued).
Proof. intros. lia. Qed.
Print Assumptions lease_ninety_five.

Theorem lease_layout_difference :
  forall issued pending, pending <= issued ->
    115 * issued + 2091 * pending =
    82 * issued + 2124 * pending + 33 * (issued - pending).
Proof. intros. lia. Qed.
Print Assumptions lease_layout_difference.

(* A vanished payload and no other history cannot distinguish two different
   current-generation occupancy decisions. This is not a byte lower bound. *)
Theorem same_generation_needs_evidence :
  forall c, compact_blocked c (SlotTombstone (epoch c) (roster_gen c) (session_epoch c))
            <> compact_blocked c SlotEmpty.
Proof. intro c. unfold compact_blocked, current. rewrite N.eqb_refl. discriminate. Qed.
Print Assumptions same_generation_needs_evidence.

(* Compare only the grant result of the existing abstract model, not gas
   charges or the bytes returned by a historical state query. *)
Theorem older_marker_is_irrelevant :
  forall c e r s signed sc vu ac mf,
    stamp e r s < stamp (epoch c) (roster_gen c) (session_epoch c) ->
    grant_session_slot c (SlotTombstone e r s) signed sc vu ac mf =
    grant_session_slot c SlotEmpty signed sc vu ac mf.
Proof.
  intros c e r s signed sc vu ac mf H.
  assert (Unused : (N.eqb e (epoch c) && N.eqb r (roster_gen c) &&
                    N.eqb s (session_epoch c))%bool = false).
  { apply Bool.not_true_is_false. rewrite !andb_true_iff, !N.eqb_eq.
    unfold stamp in H. lia. }
  unfold grant_session_slot. rewrite Unused. reflexivity.
Qed.
Print Assumptions older_marker_is_irrelevant.

Definition inside_window (h t cap deadline : N) := h <= cap /\ t <= deadline.

(* The minimum legal successor time is parent time plus one millisecond.
   This is only a statement about ordering, not a prediction of block time. *)
Theorem parent_excludes_all_children :
  forall h t cap deadline,
    (cap <= h \/ deadline <= t) <->
    (forall next, t < next -> ~ inside_window (N.succ h) next cap deadline).
Proof.
  unfold inside_window. intros h t cap deadline. split.
  - intros H next Next. lia.
  - intro NoChild. specialize (NoChild (N.succ t) (N.lt_succ_diag_r t)). lia.
Qed.
Print Assumptions parent_excludes_all_children.

Theorem clock_never_reopens :
  forall h t h' t' cap deadline, h <= h' -> t <= t' ->
    ~ inside_window h t cap deadline -> ~ inside_window h' t' cap deadline.
Proof. unfold inside_window. intros. lia. Qed.
Print Assumptions clock_never_reopens.

(* Distinct hashes and equal cleanup progress in both candidate layouts.
   Temporary records can outlive the removed permanent markers. *)
Theorem remaining_marker_cutoff :
  forall issued cleared pending, cleared <= issued ->
    (66 * (issued - cleared) + 2142 * pending <
     67 * (issued - cleared) + 2124 * pending <->
     18 * pending < issued - cleared).
Proof. intros. lia. Qed.
Print Assumptions remaining_marker_cutoff.

(* Fixed execution measurements and equal non-byte network charges.
   Only the per-byte policy price varies in this comparison. *)
Theorem full_batch_rate_cutoff :
  forall price,
    (64929124 + 219 * price < 63972350 + 1246 * price <-> 932 <= price).
Proof. intros. lia. Qed.
Print Assumptions full_batch_rate_cutoff.

(* Each nonempty head has at least one resident. The count of distinct
   hashes includes current residents, untouched old rows and evicted hashes.
   Overflow rows remain disjoint from the heads under sticky routing. *)
Theorem packed_retention :
  forall heads residents overflow distinct,
    heads <= residents -> residents + overflow <= distinct ->
    36 * heads + 31 * residents + 67 * overflow +
    36 * (residents - heads) + 67 * (distinct - (residents + overflow))
    = 67 * distinct.
Proof. intros. lia. Qed.
Print Assumptions packed_retention.

(* Four collocated hashes in a fresh head, then the same four after
   each generation change. Use native chargeable bytes, not VM gas. *)
Theorem packed_reuse_cutoff :
  forall renewals,
    (67 + 42 + 49 + 57 + (11 + 42 + 49 + 57) * renewals <
     4 * 67 + 4 * 3 * renewals <-> renewals = 0).
Proof. intros. lia. Qed.
Print Assumptions packed_reuse_cutoff.

(* Abstract one owner and prefix. Replacing the old head by a singleton
   has the same current membership as retaining all older suffixes and
   adding the new one. The independent overflow set is left untouched. *)
Theorem head_reset_exact :
  forall (old now inserted query : N) (old_member spill : N -> bool),
    old < now ->
    (spill query || N.eqb query inserted)%bool =
    (spill query || ((N.eqb old now && old_member query) || N.eqb query inserted))%bool.
Proof.
  intros old now inserted query old_member spill H.
  assert (Different : N.eqb old now = false) by (apply N.eqb_neq; lia).
  rewrite Different. reflexivity.
Qed.
Print Assumptions head_reset_exact.
