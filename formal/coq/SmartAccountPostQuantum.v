From Coq Require Import Bool.Bool Lists.List Arith.PeanoNat NArith.BinNat Lia.
Require Import SmartAccountWitnessFirst.
Import ListNotations.

(* Positions are the decoded in-range bits of a signerMask. This representation
   keeps equal classifications at distinct member positions independent. *)
Fixpoint select_positions {A : Type} (bits : list bool) (xs : list A) : list A :=
  match bits, xs with
  | b :: bs, x :: tail =>
      if b then x :: select_positions bs tail else select_positions bs tail
  | _, _ => []
  end.

Definition requires_member {A : Type} (p : A -> bool) (m : nat) (xs : list A) :=
  forall bits, length bits = length xs ->
    length (select_positions bits xs) = m ->
    existsb p (select_positions bits xs) = true.

(* Construct exactly the first k eligible positions when enough are present. *)
Fixpoint first_mask {A : Type} (q : A -> bool) (k : nat) (xs : list A) : list bool :=
  match xs with
  | [] => []
  | x :: tail =>
      let take := q x && negb (k =? 0) in
      take :: first_mask q (if take then pred k else k) tail
  end.

Lemma first_mask_spec :
  forall (A : Type) (q : A -> bool) (xs : list A) k,
    length (first_mask q k xs) = length xs /\
    select_positions (first_mask q k xs) xs = firstn k (filter q xs).
Proof.
  intros A q xs. induction xs as [|x xs IH]; intros k.
  - destruct k; now split.
  - destruct k as [|k]; simpl; destruct (q x); simpl;
      rewrite (proj1 (IH _)), (proj2 (IH _)); now split.
Qed.
Print Assumptions first_mask_spec.

Lemma unqualified_selection_bound :
  forall (A : Type) (p : A -> bool) (xs : list A) bits,
    existsb p (select_positions bits xs) = false ->
    length (select_positions bits xs) <= length (filter (fun x => negb (p x)) xs).
Proof.
  intros A p xs. induction xs as [|x xs IH]; intros [|b bits]; simpl; try lia.
  destruct b, (p x) eqn:Px; simpl; try rewrite Px; simpl;
    intro H; try discriminate; specialize (IH bits H); lia.
Qed.
Print Assumptions unqualified_selection_bound.

Theorem exact_mask_criterion :
  forall (A : Type) (p : A -> bool) (xs : list A) m,
    length (filter (fun x => negb (p x)) xs) < m <-> requires_member p m xs.
Proof.
  intros A p xs m. split.
  - intros H bits _ Size.
    destruct (existsb p (select_positions bits xs)) eqn:E; [reflexivity|].
    pose proof (unqualified_selection_bound A p xs bits E). lia.
  - intro H. apply Nat.nle_gt. intro Enough.
    destruct (first_mask_spec A (fun x => negb (p x)) xs m) as [Len Pick].
    specialize (H _ Len). rewrite Pick, firstn_length, Nat.min_l in H by exact Enough.
    specialize (H eq_refl). apply existsb_exists in H.
    destruct H as [x [Hin Px]].
    assert (In x (filter (fun y => negb (p y)) xs)) as InFilter.
    { rewrite <- (firstn_skipn m (filter (fun y => negb (p y)) xs)).
      apply in_or_app. now left. }
    apply filter_In in InFilter. destruct InFilter as [_ Np]. now rewrite Px in Np.
Qed.
Print Assumptions exact_mask_criterion.

Theorem threshold_masks_iff :
  forall c r, mode c = ModeThreshold ->
    (pq_quorum_complete c r = true <->
     requires_member (@snd N bool) (threshold_m r) (members r)).
Proof.
  intros c r Mode. unfold pq_quorum_complete, classic_count.
  rewrite Mode, Nat.ltb_lt. apply exact_mask_criterion.
Qed.
Print Assumptions threshold_masks_iff.

Theorem guardian_masks_iff :
  forall r, pq_guardian_complete (Some r) = true <->
    requires_member (@snd N bool) (guard_m r) (guardians r).
Proof.
  intro r. unfold pq_guardian_complete, classic_count.
  rewrite Nat.ltb_lt. apply exact_mask_criterion.
Qed.
Print Assumptions guardian_masks_iff.

Theorem effective_masks_iff :
  forall m xs, effective_pq_quorum_complete m xs = true <->
    requires_member (fun entry => effective_pq_member (fst entry) (snd entry)) m xs.
Proof.
  intros. unfold effective_pq_quorum_complete, effective_classic_count.
  rewrite Nat.ltb_lt. apply exact_mask_criterion.
Qed.
Print Assumptions effective_masks_iff.

(* A projection onto the control record. Dropping the pending-state links
   admits more paths, so a universal invariant here holds for linked paths too.
   Identity covers operations which do not write the control record. *)
Inductive control_step : account_control -> account_control -> Prop :=
| StepIdentity : forall c, control_step c c
| StepRotate : forall st key pq,
    control_step (st_ctrl st) (st_ctrl (rotate_custody st key pq))
| StepRevokeAll : forall c, control_step c (revoke_all_sessions c)
| StepPropose : forall c pending h m xs c' p,
    propose_threshold_state (State c pending) h m xs = Some (State c' p) ->
    control_step c c'
| StepApply : forall c p h spendable c' r,
    apply_threshold c p h spendable = Some (c', r) -> control_step c c'
| StepCancel : forall c q sig pending c',
    cancel_threshold c q sig pending = Some c' -> control_step c c'
| StepGuardians : forall c gen q sig m xs c' g,
    set_guardians c gen q sig m xs = Some (c', g) -> control_step c c'
| StepInitiate : forall c g gen q pending h key pq c' r,
    initiate_recovery c g gen q pending h key pq = Some (c', r) -> control_step c c'
| StepCancelRecovery : forall c q sig pending c',
    cancel_recovery c q sig pending = Some c' -> control_step c c'
| StepFinalize : forall c r h c',
    finalize_recovery c r h = Some c' -> control_step c c'.

Definition counters_le (a b : account_control) : Prop :=
  (epoch a <= epoch b /\ roster_gen a <= roster_gen b /\
   session_epoch a <= session_epoch b /\ guardian_gen a <= guardian_gen b)%N.

Lemma step_counters_monotone :
  forall c next, control_step c next -> counters_le c next.
Proof.
  intros c next Step. destruct Step; unfold counters_le; simpl; try lia.
  - unfold propose_threshold_state in H. cbn [st_ctrl st_pending] in H.
    destruct pending; destruct (propose_threshold _ h m xs); inversion H; simpl; lia.
  - unfold apply_threshold in H.
    destruct (_ && _)%bool; try discriminate.
    destruct (prop_m p =? 0); [destruct spendable | destruct (valid_roster_dims _ _)];
      inversion H; simpl; lia.
  - unfold cancel_threshold in H. destruct (_ && _)%bool; inversion H; simpl; lia.
  - unfold set_guardians in H. destruct (_ && _)%bool; try discriminate.
    destruct (m =? 0); [destruct xs | destruct (valid_roster_dims _ _)];
      inversion H; simpl; lia.
  - unfold initiate_recovery in H. destruct (_ && _)%bool; inversion H; simpl; lia.
  - unfold cancel_recovery in H. destruct (_ && _)%bool; inversion H; simpl; lia.
  - unfold finalize_recovery in H. destruct (_ && _)%bool; inversion H; simpl; lia.
Qed.
Print Assumptions step_counters_monotone.

Inductive control_trace : account_control -> account_control -> Prop :=
| TraceStart : forall c, control_trace c c
| TraceAppend : forall c mid last,
    control_trace c mid -> control_step mid last -> control_trace c last.

Theorem trace_counters_monotone :
  forall initial final, control_trace initial final -> counters_le initial final.
Proof.
  intros initial final Path. induction Path as [c|c mid last _ IH Step].
  - unfold counters_le. lia.
  - apply step_counters_monotone in Step. unfold counters_le in *. lia.
Qed.
Print Assumptions trace_counters_monotone.

Theorem revocation_survives_all_traces :
  forall c final sk now until contract fee scope,
    session_matches_current_gen c sk = true ->
    control_trace (revoke_all_sessions c) final ->
    authorize_session final sk now until contract fee scope = false /\
    check_witness_live final (SlotActive sk) now contract = false.
Proof.
  intros c final sk now until contract fee scope Current Path.
  apply trace_counters_monotone in Path. unfold counters_le in Path. simpl in Path.
  unfold session_matches_current_gen in Current.
  apply andb_true_iff in Current as [_ Same]. apply N.eqb_eq in Same.
  assert (N.eqb (sess_session_epoch sk) (session_epoch final) = false) as Old
    by (apply N.eqb_neq; lia).
  unfold authorize_session, check_witness_live, session_matches_current_gen.
  rewrite Old, andb_false_r. simpl. auto.
Qed.
Print Assumptions revocation_survives_all_traces.

Theorem finalized_recovery_invalidates_old_proposal_forever :
  forall c recovered r h p final now spendable,
    prop_epoch p = epoch c ->
    finalize_recovery c r h = Some recovered ->
    control_trace recovered final ->
    apply_threshold final p now spendable = None.
Proof.
  intros c recovered r h p final now spendable Old Done Path.
  apply trace_counters_monotone in Path. unfold counters_le in Path.
  unfold finalize_recovery in Done. destruct (_ && _)%bool; try discriminate.
  inversion Done; subst recovered. simpl in Path.
  assert (N.eqb (prop_epoch p) (epoch final) = false) as E by (apply N.eqb_neq; lia).
  unfold apply_threshold. rewrite E, andb_false_r. reflexivity.
Qed.
Print Assumptions finalized_recovery_invalidates_old_proposal_forever.

(* Positive policy intervals. Units are nominal milliseconds, not actual elapsed time. *)
Theorem policy_timelock_minimum :
  forall base ms, (0 < ms)%N ->
    (base <= effective_timelock_blocks base ms /\
     base * BASELINE_MS_PER_BLOCK <= ms * effective_timelock_blocks base ms)%N.
Proof.
  intros base ms Pos. unfold effective_timelock_blocks.
  assert ((ms =? 0)%N = false) as E by (apply N.eqb_neq; lia). rewrite E.
  split; [apply N.le_max_l|].
  set (x := (base * BASELINE_MS_PER_BLOCK)%N).
  set (n := (x + ms - 1)%N).
  assert (ms <> 0%N) as NZ by lia.
  pose proof (N.div_mod n ms NZ) as Quot. pose proof (N.mod_lt n ms NZ) as Rem.
  apply N.le_trans with (m := (ms * (n / ms))%N).
  - assert ((n + 1)%N = (x + ms)%N) by (unfold n; lia). lia.
  - apply N.mul_le_mono_l. apply N.le_max_r.
Qed.
Print Assumptions policy_timelock_minimum.

Theorem active_adoption_implies_existing_verification :
  forall sid status, scheme_allows_new_adoption sid status = true ->
    scheme_allows_existing_verify sid status = true.
Proof.
  intros sid status. destruct status; unfold scheme_allows_new_adoption,
    scheme_allows_existing_verify; destruct (sid =? BANNED_SCHEME_FALCON_UNPADDED);
    simpl; congruence.
Qed.
Print Assumptions active_adoption_implies_existing_verification.

Theorem retirement_is_permanent_for_fixed_schedule :
  forall sid start stop h later,
    resolve_declarative_scheme_status sid start stop h = StatusRetiring ->
    (h <= later)%N ->
    resolve_declarative_scheme_status sid start stop later = StatusRetiring /\
    scheme_allows_existing_verify sid StatusRetiring = true /\
    scheme_allows_new_adoption sid StatusRetiring = false.
Proof.
  intros sid start stop h later H Le. unfold resolve_declarative_scheme_status in *.
  destruct (sid =? 0); simpl in *; try discriminate.
  destruct (sid =? BANNED_SCHEME_FALCON_UNPADDED) eqn:B; try discriminate.
  destruct start as [ha|]; try discriminate.
  destruct (N.leb ha h) eqn:A; try discriminate.
  destruct stop as [hr|]; try discriminate.
  destruct (N.leb hr h) eqn:R; try discriminate.
  apply N.leb_le in A. apply N.leb_le in R.
  assert (N.leb ha later = true) as A' by (apply N.leb_le; lia).
  assert (N.leb hr later = true) as R' by (apply N.leb_le; lia).
  unfold scheme_allows_existing_verify, scheme_allows_new_adoption.
  rewrite A', R', B. now repeat split.
Qed.
Print Assumptions retirement_is_permanent_for_fixed_schedule.

(* Widths of the fields before hashing in sections 4.1 and 4.3. *)
Inductive signing_domain := Dnative | DsaTx | DsaAdmin | DsaGuardian | DsaMsg.

Definition signing_width (d : signing_domain) : nat :=
  match d with
  | Dnative => 4 + 32 + 1
  | DsaTx => 8 + 1 + 4 + 20 + 20 + 8 + 8 + 32
  | DsaAdmin => 11 + 1 + 4 + 20 + 20 + 8 + 8 + 1 + 32
  | DsaGuardian => 14 + 1 + 4 + 20 + 20 + 8 + 8 + 1 + 32
  | DsaMsg => 9 + 1 + 4 + 20 + 20 + 8 + 8 + 32 + 32
  end.

Theorem signing_lengths_separate_domains :
  forall d e (xs ys : list nat),
    length xs = signing_width d -> length ys = signing_width e ->
    d <> e -> xs <> ys.
Proof.
  intros d e xs ys X Y Ne Eq. subst ys. rewrite X in Y.
  destruct d, e; simpl in Y; congruence.
Qed.
Print Assumptions signing_lengths_separate_domains.

(* The following binary constants are checked against protocol/profile.json. *)
Definition ML65_PK : N := 1952%N.
Definition ML65_SIG : N := 3309%N.
Definition INVOCATION_LIMIT : N := 67072%N.
Definition ROSTER_LIMIT : N := 10%N.

Definition pushed_bytes (n : N) : N :=
  (n + if n <=? 255 then 2 else if n <=? 65535 then 3 else 5)%N.

Definition threshold_invocation (genesis : bool) (n m : N) : N :=
  pushed_bytes ((if genesis then 5 + n * (1 + ML65_PK) else 3) + m * ML65_SIG)%N.

Theorem ml_dsa_65_invocation_sizes :
  (1 + pushed_bytes ML65_PK + pushed_bytes ML65_SIG = 5268 /\
   pushed_bytes (1 + ML65_SIG) = 3313 /\
   pushed_bytes (2 + ML65_PK + ML65_SIG) = 5266 /\
   pushed_bytes (33 + ML65_SIG) = 3345 /\
   threshold_invocation false 10 10 = 33096 /\
   threshold_invocation true 10 10 = 52628)%N.
Proof. vm_compute. now repeat split. Qed.
Print Assumptions ml_dsa_65_invocation_sizes.

Theorem ml_dsa_65_threshold_budget :
  forall genesis n m, (1 <= m <= n)%N -> (n <= ROSTER_LIMIT)%N ->
    (threshold_invocation genesis n m <= INVOCATION_LIMIT)%N.
Proof.
  intros genesis n m Size Bound.
  unfold threshold_invocation, pushed_bytes, ROSTER_LIMIT, ML65_PK, ML65_SIG, INVOCATION_LIMIT in *.
  destruct genesis; repeat match goal with
  | |- context [if ?b then _ else _] => destruct b eqn:?
  end; lia.
Qed.
Print Assumptions ml_dsa_65_threshold_budget.

(* Only the live custody commitment indexes the map. The compact witness has
   no algorithm or public key field. Cryptographic functions are abstract. *)
Section RegisteredPayments.
  Variable commit : N -> N -> N.
  Variable eligible : N -> bool.
  Variable signed : N -> N -> bool.

  Definition registered_payment (keys : N -> option (N * N))
      (c : account_control) (expected_sid signed_epoch signed_gen : N) : bool :=
    match keys (custody_key c) with
    | None => false
    | Some (sid, pk) =>
        N.eqb sid expected_sid &&
        N.eqb (commit sid pk) (custody_key c) &&
        eligible sid &&
        check_witness_live_all c TagSingle signed_epoch signed_gen
          (signed sid pk) SlotEmpty 0%N 0%N
    end.

  Theorem registered_payment_exact :
    forall keys c sid ep gen,
      registered_payment keys c sid ep gen = true <->
      exists pk, keys (custody_key c) = Some (sid, pk) /\
        commit sid pk = custody_key c /\ eligible sid = true /\
        mode c = ModeSingleKey /\ ep = epoch c /\ gen = roster_gen c /\
        signed sid pk = true.
  Proof.
    intros keys c sid ep gen.
    unfold registered_payment, check_witness_live_all.
    destruct (keys (custody_key c)) as [[s p]|].
    - destruct (mode c); repeat rewrite andb_true_iff;
        repeat rewrite N.eqb_eq.
      + split.
        * intros [[[Hs Hk] He] [[Hp Hg] Hv]]. subst s.
          exists p. auto 10.
        * intros [pk [Hrow H]]. inversion Hrow; subst. intuition.
      + split; [intuition discriminate | intros [pk [_ [_ [_ [H _]]]]]; discriminate].
    - split; [discriminate | intros [pk [H _]]; discriminate].
  Qed.

  Theorem registered_payment_unrelated_rows :
    forall (keys keys' : N -> option (N * N)) c sid ep gen,
      keys (custody_key c) = keys' (custody_key c) ->
      registered_payment keys c sid ep gen = registered_payment keys' c sid ep gen.
  Proof.
    intros keys keys' c sid ep gen H. unfold registered_payment. now rewrite H.
  Qed.

  Theorem registered_payment_old_epoch_after_rotation :
    forall keys st new_key pq sid gen,
      registered_payment keys (st_ctrl (rotate_custody st new_key pq))
        sid (epoch (st_ctrl st)) gen = false.
  Proof.
    intros keys st new_key pq sid gen.
    apply Bool.not_true_is_false. rewrite registered_payment_exact.
    intros [pk [_ [_ [_ [_ [H _]]]]]]. simpl in H. lia.
  Qed.
End RegisteredPayments.
Print Assumptions registered_payment_exact.
Print Assumptions registered_payment_unrelated_rows.
Print Assumptions registered_payment_old_epoch_after_rotation.
