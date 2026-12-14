(* Atomic fee accounting for one parent-state plan. The VM supplies ordered
   receipt facts. The application and the validator voting protocol are outside
   this model. All transactions here use the same payer. *)
From Coq Require Import Bool.Bool Lists.List NArith.NArith Lia.
Import ListNotations.
Local Open Scope N_scope.

Record Context := BlockAt {
  enabled : bool; activation : N; height : N;
  parent_service : bool; parent_plan : bool;
  start : N; finish : N; cap : N
}.

Definition eligible (c : Context) (expiry : N) : bool :=
  enabled c && (activation c <=? height c) && parent_service c && parent_plan c &&
  (start c <=? height c) && (height c <=? expiry) && (expiry <=? finish c).

Theorem window_exact : forall c expiry,
  eligible c expiry = true <->
  enabled c = true /\ activation c <= height c /\
  parent_service c = true /\ parent_plan c = true /\
  start c <= height c /\ height c <= expiry /\ expiry <= finish c.
Proof.
  intros. unfold eligible. repeat rewrite andb_true_iff.
  repeat rewrite N.leb_le. tauto.
Qed.
Print Assumptions window_exact.

Record Receipt := Outcome {
  halted : bool; created : bool; requested : bool;
  transfer : option (bool * bool)
}.

Definition successful (r : Receipt) : bool :=
  halted r && created r &&
  match requested r, transfer r with
  | false, None => true
  | true, Some (returned, event) => returned && event
  | _, _ => false
  end.

Theorem receipt_exact : forall r,
  successful r = true <->
  halted r = true /\ created r = true /\
    ((requested r = false /\ transfer r = None) \/
     (requested r = true /\ transfer r = Some (true, true))).
Proof.
  intros [h a m t]. destruct h, a, m, t as [[b e]|].
  all: try destruct b, e.
  all: unfold successful; simpl; intuition congruence.
Qed.
Print Assumptions receipt_exact.

Inductive Row :=
  | Ordinary (fee : N) (application_halted : bool)
  | Sponsored (fee id expiry : N) (result : Receipt).

Record State := Funds {
  balance : N; budget : N; slots : N; used : list N
}.

Definition cost (t : Row) := match t with
  | Ordinary f _ | Sponsored f _ _ _ => f end.
Definition subsidy (t : Row) := match t with
  | Ordinary _ _ => 0 | Sponsored f _ _ _ => f end.
Definition places (t : Row) := match t with
  | Ordinary _ _ => 0 | Sponsored _ _ _ _ => 1 end.

Definition step (c : Context) (s : State) (t : Row) : option State :=
  if cost t <=? balance s then
    match t with
    | Ordinary f _ =>
        Some (Funds (balance s - f) (budget s) (slots s) (used s))
    | Sponsored f id expiry r =>
        if successful r then
          if eligible c expiry && (0 <? f) && (f <=? cap c) &&
             (f <=? budget s) && (1 <=? slots s) &&
             negb (existsb (N.eqb id) (used s))
          then Some (Funds (balance s - f) (budget s - f) (slots s - 1) (id :: used s))
          else None
        else None
    end
  else None.

Theorem sponsorship_exact : forall c s f id expiry r,
  (exists next, step c s (Sponsored f id expiry r) = Some next) <->
  f <= balance s /\ successful r = true /\ eligible c expiry = true /\
  0 < f /\ f <= cap c /\ f <= budget s /\ 1 <= slots s /\ ~ In id (used s).
Proof.
  intros. unfold step. cbn [cost].
  assert (fresh : negb (existsb (N.eqb id) (used s)) = true <-> ~ In id (used s)).
  { rewrite negb_true_iff, <- not_true_iff_false, existsb_exists.
    split.
    - intros H Hin. apply H. exists id. split; [exact Hin|apply N.eqb_refl].
    - intros H [x [Hin eq]]. apply N.eqb_eq in eq. subst. contradiction. }
  rewrite <- fresh. repeat rewrite <- N.leb_le. rewrite <- N.ltb_lt.
  destruct (f <=? balance s), (successful r); try (split; [intros [x H]; discriminate|intuition congruence]).
  destruct (_ && _) eqn:ok.
  - repeat rewrite andb_true_iff in ok. split; [tauto|intros; eexists; reflexivity].
  - split; [intros [x H]; discriminate|]. intros H.
    apply not_true_iff_false in ok. exfalso. apply ok. repeat rewrite andb_true_iff. tauto.
Qed.
Print Assumptions sponsorship_exact.

Fixpoint trial (c : Context) (s : State) (txs : list Row) : option State :=
  match txs with
  | [] => Some s
  | t :: ts =>
      match step c s t with
      | Some next => trial c next ts
      | None => None
      end
  end.

Theorem failure_discards_block : forall before after c s f id expiry r,
  successful r = false ->
  trial c s (before ++ Sponsored f id expiry r :: after) = None.
Proof.
  induction before as [|t ts IH]; intros after c s f id expiry r bad.
  - cbn [app trial]. unfold step. cbn [cost]. rewrite bad.
    destruct (f <=? balance s); reflexivity.
  - cbn [app trial]. destruct (step c s t); [now apply IH|reflexivity].
Qed.
Print Assumptions failure_discards_block.

Theorem ordinary_fault_fee : forall c s fee,
  fee <= balance s ->
  trial c s [Ordinary fee false] =
    Some (Funds (balance s - fee) (budget s) (slots s) (used s)).
Proof.
  intros c s fee ok. cbn [trial]. unfold step. cbn [cost]. rewrite (proj2 (N.leb_le _ _) ok).
  reflexivity.
Qed.
Print Assumptions ordinary_fault_fee.

Definition total (measure : Row -> N) (txs : list Row) :=
  fold_right (fun t acc => measure t + acc) 0 txs.

Theorem accepted_accounting : forall txs c s final,
  trial c s txs = Some final ->
  balance final + total cost txs = balance s /\
  budget final + total subsidy txs = budget s /\
  slots final + total places txs = slots s.
Proof.
  unfold total. induction txs as [|t ts IH]; intros c s final ok.
  - inversion ok; subst. simpl. lia.
  - cbn [trial] in ok. destruct (step c s t) as [next|] eqn:E; [|discriminate].
    specialize (IH c next final ok).
    unfold step in E. destruct (cost t <=? balance s) eqn:gas; [|discriminate].
    apply N.leb_le in gas. destruct t as [f h|f id expiry r].
    + inversion E; subst next. cbn [balance budget slots fold_right cost subsidy places] in *.
      lia.
    + destruct (successful r); [|discriminate].
      destruct (_ && _) eqn:allowed; [|discriminate].
      repeat rewrite andb_true_iff in allowed. repeat rewrite N.leb_le in allowed.
      inversion E; subst next. cbn [balance budget slots fold_right cost subsidy places] in *.
      lia.
Qed.
Print Assumptions accepted_accounting.

Fixpoint claims (txs : list Row) : list N :=
  match txs with
  | [] => []
  | Ordinary _ _ :: ts => claims ts
  | Sponsored _ id _ _ :: ts => id :: claims ts
  end.

Theorem usage_exact : forall txs c s final,
  trial c s txs = Some final -> used final = rev (claims txs) ++ used s.
Proof.
  induction txs as [|t ts IH]; intros c s final ok.
  - inversion ok. reflexivity.
  - cbn [trial] in ok. destruct (step c s t) as [next|] eqn:E; [|discriminate].
    rewrite (IH c next final ok). unfold step in E.
    destruct (cost t <=? balance s); [|discriminate]. destruct t as [f h|f id expiry r].
    + inversion E. reflexivity.
    + destruct (successful r); [|discriminate]. destruct (_ && _); [|discriminate].
      inversion E; subst next. cbn [used claims rev]. rewrite <- app_assoc. reflexivity.
Qed.
Print Assumptions usage_exact.

Theorem no_reuse : forall txs c s final,
  NoDup (used s) -> trial c s txs = Some final -> NoDup (used final).
Proof.
  induction txs as [|t ts IH]; intros c s final unique ok.
  - inversion ok; subst. exact unique.
  - cbn [trial] in ok. destruct (step c s t) as [next|] eqn:E; [|discriminate].
    apply (IH c next final); [|exact ok].
    unfold step in E. destruct (cost t <=? balance s); [|discriminate].
    destruct t as [f h|f id expiry r].
    + inversion E; subst. exact unique.
    + destruct (successful r); [|discriminate].
      destruct (_ && _) eqn:allowed; [|discriminate].
      apply andb_true_iff in allowed as [_ fresh]. apply negb_true_iff in fresh.
      inversion E; subst next. cbn [used]. constructor; [|exact unique].
      intro present. assert (existsb (N.eqb id) (used s) = true).
      { apply existsb_exists. exists id. split; [exact present|apply N.eqb_refl]. }
      congruence.
Qed.
Print Assumptions no_reuse.

(* Mode 3 has one address-indexed counter per plan. The facts below are
   supplied for the actual execution order, including the target revision
   immediately before each call. A fresh plan starts with zero counters. *)
Record ActionPlan := Limits {
  window : Context; plan_count : N; per_user : N
}.

Record Action := Invocation {
  actor : N; action_fee : N; valid_until : N;
  actor_signed : bool; address_allowed : bool; bound_script : bool;
  target_installed : bool; target_at_parent : bool; target_at_entry : bool;
  confined : bool; call_halted : bool; returned_true : bool
}.

Record ActionState := ActionFunds {
  gas : N; allowance : N; places_left : N; uses : N -> N
}.

Definition action_policy (p : ActionPlan) (a : Action) : bool :=
  actor_signed a && address_allowed a && bound_script a &&
  target_installed a && target_at_parent a && target_at_entry a &&
  confined a && call_halted a && returned_true a &&
  eligible (window p) (valid_until a) &&
  (0 <? per_user p) && (per_user p <=? plan_count p) &&
  (0 <? action_fee a) && (action_fee a <=? cap (window p)).

Theorem action_policy_exact : forall p a,
  action_policy p a = true <->
  actor_signed a = true /\ address_allowed a = true /\ bound_script a = true /\
  target_installed a = true /\ target_at_parent a = true /\ target_at_entry a = true /\
  confined a = true /\ call_halted a = true /\ returned_true a = true /\
  eligible (window p) (valid_until a) = true /\
  0 < per_user p /\ per_user p <= plan_count p /\
  0 < action_fee a /\ action_fee a <= cap (window p).
Proof.
  intros. unfold action_policy. repeat rewrite andb_true_iff.
  repeat rewrite N.leb_le. repeat rewrite N.ltb_lt.
  split; intro H; repeat match goal with H : _ /\ _ |- _ => destruct H end;
    repeat split; assumption.
Qed.
Print Assumptions action_policy_exact.

Definition debit_action (s : ActionState) (a : Action) : ActionState :=
  ActionFunds (gas s - action_fee a) (allowance s - action_fee a)
    (places_left s - 1)
    (fun who => uses s who + if who =? actor a then 1 else 0).

Definition action_step (p : ActionPlan) (s : ActionState) (a : Action) :=
  if action_policy p a && (action_fee a <=? gas s) &&
     (action_fee a <=? allowance s) && (0 <? places_left s) &&
     (uses s (actor a) <? per_user p)
  then Some (debit_action s a) else None.

Theorem action_step_exact : forall p s a next,
  action_step p s a = Some next <->
  action_policy p a = true /\ action_fee a <= gas s /\ action_fee a <= allowance s /\
  0 < places_left s /\ uses s (actor a) < per_user p /\ next = debit_action s a.
Proof.
  intros. unfold action_step.
  assert (branch : forall (b : bool) (v : ActionState),
    (if b then Some v else None) = Some next <-> b = true /\ next = v).
  { intros [] v; intuition congruence. }
  rewrite branch. repeat rewrite andb_true_iff.
  repeat rewrite N.leb_le. repeat rewrite N.ltb_lt. tauto.
Qed.
Print Assumptions action_step_exact.

Fixpoint action_trial (p : ActionPlan) (s : ActionState) (rows : list Action) :=
  match rows with
  | [] => Some s
  | a :: tail =>
      match action_step p s a with
      | Some next => action_trial p next tail
      | None => None
      end
  end.

Definition settle_actions (p : ActionPlan) (parent : ActionState) (rows : list Action) :=
  match action_trial p parent rows with
  | Some final => final
  | None => parent
  end.

(* The two calls need not have equal fees. Equality at every shared limit
   suffices, provided both calls meet their own execution conditions. *)
Theorem action_pair_exact : forall p s a b,
  actor b = actor a ->
  ((exists final, action_trial p s [a; b] = Some final) <->
   action_policy p a = true /\ action_policy p b = true /\
   action_fee a + action_fee b <= gas s /\
   action_fee a + action_fee b <= allowance s /\
   2 <= places_left s /\ uses s (actor a) + 2 <= per_user p).
Proof.
  intros p s a b same. split.
  - intros [final ok]. cbn [action_trial] in ok.
    destruct (action_step p s a) as [mid|] eqn:one; [|discriminate].
    destruct (action_step p mid b) as [last|] eqn:two; [|discriminate].
    apply action_step_exact in one as (A & G & B & S & U & ->).
    apply action_step_exact in two as (A' & G' & B' & S' & U' & _).
    cbn [debit_action gas allowance places_left uses] in G', B', S', U'.
    rewrite same, N.eqb_refl in U'. repeat split; try assumption; lia.
  - intros (A & A' & G & B & S & U).
    assert (one : action_step p s a = Some (debit_action s a)).
    { apply action_step_exact. repeat split; try assumption; lia. }
    assert (two : action_step p (debit_action s a) b =
                  Some (debit_action (debit_action s a) b)).
    { apply action_step_exact. cbn [debit_action gas allowance places_left uses].
      rewrite same, N.eqb_refl. repeat split; try assumption; lia. }
    cbn [action_trial]. rewrite one, two. eexists. reflexivity.
Qed.
Print Assumptions action_pair_exact.

Definition action_sum (metric : Action -> N) (rows : list Action) :=
  fold_right (fun item acc => metric item + acc) 0 rows.

Definition occurrences (who : N) :=
  action_sum (fun item => if who =? actor item then 1 else 0).

Theorem action_block_accounting : forall rows p s final who,
  action_trial p s rows = Some final ->
  gas final + action_sum action_fee rows = gas s /\
  allowance final + action_sum action_fee rows = allowance s /\
  places_left final + action_sum (fun _ => 1) rows = places_left s /\
  uses final who = uses s who + occurrences who rows /\
  (uses s who <= per_user p -> uses final who <= per_user p).
Proof.
  unfold occurrences, action_sum. induction rows as [|a tail IH]; intros p s final who ok.
  - inversion ok; subst. cbn [fold_right]. lia.
  - cbn [action_trial] in ok.
    destruct (action_step p s a) as [mid|] eqn:one; [|discriminate].
    specialize (IH p mid final who ok).
    apply action_step_exact in one as (_ & G & B & S & U & ->).
    cbn [debit_action gas allowance places_left uses fold_right] in *.
    destruct (who =? actor a) eqn:same; [apply N.eqb_eq in same; subst who|]; lia.
Qed.
Print Assumptions action_block_accounting.

Theorem action_quota_exceeded : forall rows p s who,
  uses s who <= per_user p ->
  per_user p < uses s who + occurrences who rows ->
  action_trial p s rows = None /\ settle_actions p s rows = s.
Proof.
  intros rows p s who valid over. unfold settle_actions.
  destruct (action_trial p s rows) as [final|] eqn:ok; [|split; reflexivity].
  pose proof (action_block_accounting rows p s final who ok). lia.
Qed.
Print Assumptions action_quota_exceeded.

Theorem action_failure_rollback : forall before after p s a,
  action_policy p a = false ->
  action_trial p s (before ++ a :: after) = None /\
  settle_actions p s (before ++ a :: after) = s.
Proof.
  intros before after p s a bad.
  assert (failed : action_trial p s (before ++ a :: after) = None).
  { revert s. induction before as [|item tail IH]; intros s; cbn [app action_trial].
    - unfold action_step. rewrite bad. reflexivity.
    - destruct (action_step p s item); [apply IH|reflexivity]. }
  unfold settle_actions. rewrite failed. split; reflexivity.
Qed.
Print Assumptions action_failure_rollback.
