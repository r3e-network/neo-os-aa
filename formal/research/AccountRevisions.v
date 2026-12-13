(* Equality of generation inputs, not the validity of a signature or a
   transaction. Use unbounded sums over one componentwise monotone history. *)
From Coq Require Import NArith.NArith Lia.
Local Open Scope N_scope.

Definition authority (e r : N) := e + r.
Definition delegation (e r s : N) := e + r + s.
Definition recovery (e g : N) := e + g.

Theorem authority_match :
  forall e r e' r', e <= e' -> r <= r' ->
    (authority e r = authority e' r' <-> e = e' /\ r = r').
Proof. unfold authority. intros. lia. Qed.
Print Assumptions authority_match.

Theorem delegation_match :
  forall e r s e' r' s', e <= e' -> r <= r' -> s <= s' ->
    (delegation e r s = delegation e' r' s' <-> e = e' /\ r = r' /\ s = s').
Proof. unfold delegation. intros. lia. Qed.
Print Assumptions delegation_match.

Theorem recovery_match :
  forall e g e' g', e <= e' -> g <= g' ->
    (recovery e g = recovery e' g' <-> e = e' /\ g = g').
Proof. unfold recovery. intros. lia. Qed.
Print Assumptions recovery_match.

Theorem guardian_update_match :
  forall e r g e' r' g', e <= e' -> r <= r' -> g <= g' ->
    ((authority e r = authority e' r' /\ recovery e g = recovery e' g') <->
     e = e' /\ r = r' /\ g = g').
Proof. unfold authority, recovery. intros. lia. Qed.
Print Assumptions guardian_update_match.

Theorem independent_histories :
  exists e r s g e' r' s' g',
    e <> e' /\ authority e r = authority e' r' /\
    delegation e r s = delegation e' r' s' /\ recovery e g = recovery e' g'.
Proof.
  exists 2, 0, 0, 0, 1, 1, 0, 1. unfold authority, delegation, recovery. lia.
Qed.
Print Assumptions independent_histories.
