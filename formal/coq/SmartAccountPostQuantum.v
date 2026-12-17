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
| StepPropose : forall c pending h m xs spendable c' p,
    propose_threshold_state (State c pending) h m xs spendable = Some (State c' p) ->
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
    destruct pending; destruct (propose_threshold _ h m xs spendable); inversion H; simpl; lia.
  - unfold apply_threshold in H.
    destruct (_ && _)%bool; try discriminate.
    destruct (prop_m p =? 0); [destruct (spendable && explicit_custody_target _ _) | destruct (valid_roster_dims _ _)];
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

(* Resolve fork names to heights before applying the registry rules.
   Invalid configuration, an absent row and visible status 0 are distinct. *)
Record scheme_schedule := Schedule {
  introduced_at : option N;
  active_at : option N;
  retiring_at : option N;
  retired_at : option N
}.

Definition consecutive (ordered : N -> N -> bool) (a b : option N) : bool :=
  match a, b with
  | _, None => true
  | None, Some _ => false
  | Some x, Some y => ordered x y
  end.

Definition schedule_ok (s : scheme_schedule) : bool :=
  consecutive N.leb (introduced_at s) (active_at s) &&
  consecutive N.ltb (active_at s) (retiring_at s) &&
  consecutive N.ltb (retiring_at s) (retired_at s).

Inductive registry_result :=
| InvalidSchedule
| HiddenScheme
| VisibleScheme (status : scheme_status).

Definition reached (h : N) (at_height : option N) : bool :=
  match at_height with None => false | Some t => N.leb t h end.

Definition registry_at (sid : nat) (s : scheme_schedule) (h : N) : registry_result :=
  if schedule_ok s then
    if reached h (introduced_at s) then
      if reached h (retired_at s) then VisibleScheme StatusReserved
      else VisibleScheme (resolve_declarative_scheme_status sid (active_at s) (retiring_at s) h)
    else HiddenScheme
  else InvalidSchedule.

Definition follows (order : N -> N -> Prop) (a b : option N) : Prop :=
  match b with
  | None => True
  | Some y => match a with Some x => order x y | None => False end
  end.

Theorem invalid_schedule_rejected_iff :
  forall sid s h, registry_at sid s h <> InvalidSchedule <->
    follows N.le (introduced_at s) (active_at s) /\
    follows N.lt (active_at s) (retiring_at s) /\
    follows N.lt (retiring_at s) (retired_at s).
Proof.
  intros sid s h.
  assert (ok : registry_at sid s h <> InvalidSchedule <-> schedule_ok s = true).
  { unfold registry_at. destruct (schedule_ok s), (reached h (introduced_at s)),
      (reached h (retired_at s)); split; intros; congruence. }
  rewrite ok. unfold schedule_ok. repeat rewrite andb_true_iff.
  destruct s as [[i|] [a|] [r|] [t|]]; cbn [introduced_at active_at retiring_at retired_at consecutive follows];
    rewrite ?N.leb_le, ?N.ltb_lt; intuition congruence.
Qed.
Print Assumptions invalid_schedule_rejected_iff.

Theorem scheme_visibility_before_introduction :
  forall sid s h, schedule_ok s = true ->
    (registry_at sid s h = HiddenScheme <->
     match introduced_at s with None => True | Some i => (h < i)%N end).
Proof.
  intros sid s h valid. unfold registry_at. rewrite valid.
  destruct (introduced_at s) as [i|]; cbn [reached]; [|tauto].
  destruct (N.leb i h) eqn:H.
  - apply N.leb_le in H. destruct (reached h (retired_at s)); split; intro; [discriminate|lia|discriminate|lia].
  - apply N.leb_gt in H. tauto.
Qed.
Print Assumptions scheme_visibility_before_introduction.

Theorem complete_scheme_timeline :
  forall sid i a r t h, sid <> 0 -> sid <> BANNED_SCHEME_FALCON_UNPADDED ->
    (i <= a < r)%N -> (r < t)%N ->
    let row := registry_at sid (Schedule (Some i) (Some a) (Some r) (Some t)) h in
    ((h < i)%N -> row = HiddenScheme) /\
    ((i <= h < a)%N -> row = VisibleScheme StatusReserved) /\
    ((a <= h < r)%N -> row = VisibleScheme StatusActive) /\
    ((r <= h < t)%N -> row = VisibleScheme StatusRetiring) /\
    ((t <= h)%N -> row = VisibleScheme StatusReserved).
Proof.
  intros sid i a r t h nonzero allowed [ia ar] rt.
  assert (ok : schedule_ok (Schedule (Some i) (Some a) (Some r) (Some t)) = true).
  { unfold schedule_ok. repeat rewrite andb_true_iff.
    cbn [consecutive introduced_at active_at retiring_at retired_at].
    now rewrite N.leb_le, !N.ltb_lt. }
  unfold registry_at. rewrite ok.
  cbn [introduced_at active_at retiring_at retired_at reached].
  unfold resolve_declarative_scheme_status.
  apply Nat.eqb_neq in nonzero. apply Nat.eqb_neq in allowed.
  rewrite nonzero, allowed. cbn [orb].
  destruct (N.leb_spec0 i h), (N.leb_spec0 t h),
           (N.leb_spec0 a h), (N.leb_spec0 r h);
    repeat split; intros; try reflexivity; lia.
Qed.
Print Assumptions complete_scheme_timeline.

Theorem full_retirement_is_permanent :
  forall sid s h later, schedule_ok s = true ->
    reached h (introduced_at s) = true -> reached h (retired_at s) = true ->
    (h <= later)%N -> registry_at sid s later = VisibleScheme StatusReserved /\
    scheme_allows_existing_verify sid StatusReserved = false /\
    scheme_allows_new_adoption sid StatusReserved = false.
Proof.
  intros sid s h later valid intro cutoff le.
  assert (forward : forall start, reached h start = true -> reached later start = true).
  { intros [t|] H; [|discriminate]. cbn [reached] in *. apply N.leb_le.
    apply N.leb_le in H. lia. }
  unfold registry_at. rewrite valid, (forward _ intro), (forward _ cutoff).
  unfold scheme_allows_existing_verify, scheme_allows_new_adoption.
  rewrite andb_false_r. now repeat split.
Qed.
Print Assumptions full_retirement_is_permanent.

Theorem permanently_reserved_row :
  forall s h status,
    registry_at BANNED_SCHEME_FALCON_UNPADDED s h = VisibleScheme status ->
    status = StatusReserved.
Proof.
  intros s h status. unfold registry_at. destruct (schedule_ok s),
    (reached h (introduced_at s)), (reached h (retired_at s)); intros E; inversion E; reflexivity.
Qed.
Print Assumptions permanently_reserved_row.

Definition role_allowed (sid : nat) (row : registry_result) (incumbent : bool) :=
  match row with
  | VisibleScheme status =>
      scheme_allows_new_adoption sid status ||
        (incumbent && scheme_allows_existing_verify sid status)
  | _ => false
  end.

Theorem retiring_preserves_only_existing_roles :
  forall sid s h incumbent, registry_at sid s h = VisibleScheme StatusRetiring ->
    role_allowed sid (registry_at sid s h) incumbent = incumbent.
Proof.
  intros sid s h incumbent row.
  assert (unbanned : sid <> BANNED_SCHEME_FALCON_UNPADDED).
  { intro bad. subst. pose proof (permanently_reserved_row _ _ _ row). discriminate. }
  apply Nat.eqb_neq in unbanned. rewrite row. unfold role_allowed.
  unfold scheme_allows_new_adoption, scheme_allows_existing_verify.
  rewrite unbanned. now destruct incumbent.
Qed.
Print Assumptions retiring_preserves_only_existing_roles.

(* With no final cutoff, the inner resolver retains the migration state. *)
Theorem retiring_without_cutoff_remains_usable :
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
Print Assumptions retiring_without_cutoff_remains_usable.

(* Widths of the fields before hashing in sections 4.1 and 4.3. *)
Inductive signing_domain := DsaTx | DsaAdmin | DsaGuardian | DsaMsg.

Definition signing_width (d : signing_domain) : nat :=
  match d with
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
Definition UOV_PK : N := 66576%N.
Definition UOV_SIG : N := 96%N.
Definition SQI_PK : N := 83%N.
Definition SQI_SIG : N := 200%N.
Definition FALCON1024_PK : N := 1793%N.
Definition FALCON1024_SIG : N := 1280%N.
Definition ML65_PK : N := 1952%N.
Definition ML65_SIG : N := 3309%N.
Definition INVOCATION_LIMIT : N := 67072%N.
Definition ROSTER_LIMIT : N := 10%N.

Definition pushed_bytes (n : N) : N :=
  (n + if n <=? 255 then 2 else if n <=? 65535 then 3 else 5)%N.

Theorem iara_pq_invocation_sizes :
  (pushed_bytes (2 + UOV_PK + UOV_SIG) = 66679 /\
   pushed_bytes (1 + UOV_SIG) = 99 /\
   pushed_bytes (2 + SQI_PK + SQI_SIG) = 288 /\
   pushed_bytes (1 + SQI_SIG) = 203 /\
   pushed_bytes (2 + FALCON1024_PK + FALCON1024_SIG) = 3078 /\
   pushed_bytes (1 + FALCON1024_SIG) = 1284 /\
   66679 <= INVOCATION_LIMIT)%N.
Proof. vm_compute. now repeat split. Qed.
Print Assumptions iara_pq_invocation_sizes.

Definition threshold_invocation (genesis : bool) (n m : N) : N :=
  pushed_bytes ((if genesis then 5 + n * (1 + ML65_PK) else 3) + m * ML65_SIG)%N.

Theorem ml_dsa_65_invocation_sizes :
  (pushed_bytes (1 + ML65_SIG) = 3313 /\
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

(* Neither the scheme identifier nor the public key is a payment input.
   The registered row supplies both. The existing predicate checks the binding,
   authorization generations, height-specific eligibility and signature. *)
Section OnChainCredential.
  Variable make_commitment : N -> N -> N.
  Variable confirms : N -> N -> bool.
  Variable plan : N -> scheme_schedule.

  Definition payment_eligible (h sid : N) :=
    role_allowed (N.to_nat sid) (registry_at (N.to_nat sid) (plan sid) h) true.

  Definition payment_at (h : N) (keys : N -> option (N * N))
      (c : account_control) (ep gen : N) : bool :=
    match keys (custody_key c) with
    | None => false
    | Some (sid, _) =>
        registered_payment make_commitment (payment_eligible h) confirms keys c sid ep gen
    end.

  Theorem payment_resolves_registered_credential :
    forall h keys c ep gen, payment_at h keys c ep gen = true <->
      exists sid pk, keys (custody_key c) = Some (sid, pk) /\
        make_commitment sid pk = custody_key c /\ payment_eligible h sid = true /\
        mode c = ModeSingleKey /\ ep = epoch c /\ gen = roster_gen c /\
        confirms sid pk = true.
  Proof.
    intros h keys c ep gen. unfold payment_at.
    destruct (keys (custody_key c)) as [[sid pk]|] eqn:row.
    - rewrite registered_payment_exact, row. split.
      + intros [p [same rest]]. exists sid, p. exact (conj same rest).
      + intros [s [p [same rest]]]. injection same as Es Ep. subst s p.
        exists pk. split; [reflexivity | exact rest].
    - split; [discriminate|]. intros [s [p [contra _]]]. discriminate.
  Qed.

  Theorem retired_credential_cannot_pay :
    forall sid pk h later keys c ep gen,
      keys (custody_key c) = Some (sid, pk) ->
      schedule_ok (plan sid) = true ->
      reached h (introduced_at (plan sid)) = true -> reached h (retired_at (plan sid)) = true ->
      (h <= later)%N -> payment_at later keys c ep gen = false.
  Proof.
    intros sid pk h later keys c ep gen key ok intro cutoff le.
    apply Bool.not_true_is_false. rewrite payment_resolves_registered_credential.
    intros [s [p [recorded [_ [can_pay _]]]]].
    rewrite key in recorded. inversion recorded; subst s p.
    destruct (full_retirement_is_permanent (N.to_nat sid) _ _ _ ok intro cutoff le)
      as [status [verify adopt]].
    unfold payment_eligible in can_pay. rewrite status in can_pay.
    unfold role_allowed in can_pay. rewrite verify, adopt in can_pay. discriminate.
  Qed.
End OnChainCredential.

Print Assumptions payment_resolves_registered_credential.
Print Assumptions retired_credential_cannot_pay.

(* Scale both stored endpoints once, when the proposal is recorded.  The
   abstract core uses the 15 s baseline.  This adapter adds checked UInt32
   heights without changing target selection, authorization or versions. *)
Definition THRESHOLD_U32_MAX : N := 4294967295%N.

Definition checked_threshold_window (height ms : N) : option (N * N) :=
  let wait := effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms in
  let width := effective_timelock_blocks THRESHOLD_WINDOW_BLOCKS ms in
  let ready := (height + wait)%N in
  let last := (ready + width)%N in
  if (height <=? THRESHOLD_U32_MAX)%N && (ms <=? THRESHOLD_U32_MAX)%N &&
     (wait <=? THRESHOLD_U32_MAX)%N && (ready <=? THRESHOLD_U32_MAX)%N &&
     (width <=? THRESHOLD_U32_MAX)%N && (last <=? THRESHOLD_U32_MAX)%N
  then Some (ready, last) else None.

Theorem checked_threshold_window_iff :
  forall h ms ready last,
    checked_threshold_window h ms = Some (ready, last) <->
    (ms <= THRESHOLD_U32_MAX /\
     ready = h + effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms /\
     last = ready + effective_timelock_blocks THRESHOLD_WINDOW_BLOCKS ms /\
     last <= THRESHOLD_U32_MAX)%N.
Proof.
  intros h ms ready last.
  assert (guard : forall (b : bool) (xy : N * N),
    (if b then Some xy else None) = Some (ready, last) <->
    b = true /\ xy = (ready, last)).
  { intros [] xy; simpl; intuition congruence. }
  unfold checked_threshold_window. rewrite guard, !andb_true_iff, !N.leb_le.
  split.
  - intros [H E]. inversion E; subst; lia.
  - intros [H [R [L M]]]. subst last ready. split; [lia | reflexivity].
Qed.
Print Assumptions checked_threshold_window_iff.

Theorem checked_threshold_window_profiles :
  forall h,
    checked_threshold_window h 3000%N =
      (if (h <=? 4294564095)%N then Some (h + 201600, h + 403200)%N else None) /\
    checked_threshold_window h 15000%N =
      (if (h <=? 4294886655)%N then Some (h + 40320, h + 80640)%N else None) /\
    checked_threshold_window h 0%N = checked_threshold_window h 15000%N.
Proof.
  intro h.
  assert (at_rate : forall ms delay width limit,
    (ms <= THRESHOLD_U32_MAX)%N ->
    effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms = delay ->
    effective_timelock_blocks THRESHOLD_WINDOW_BLOCKS ms = width ->
    (limit + delay + width = THRESHOLD_U32_MAX)%N ->
    checked_threshold_window h ms =
      (if (h <=? limit)%N then Some (h + delay, h + (delay + width))%N else None)).
  { intros ms delay width limit M D W L.
    destruct (h <=? limit)%N eqn:E.
    - apply N.leb_le in E. apply checked_threshold_window_iff. rewrite D, W. lia.
    - apply N.leb_gt in E. destruct (checked_threshold_window h ms) as [[r f]|] eqn:A; auto.
      apply checked_threshold_window_iff in A. rewrite D, W in A. lia. }
  split.
  - exact (at_rate 3000%N 201600%N 201600%N 4294564095%N
      (ltac:(unfold THRESHOLD_U32_MAX; lia)) eq_refl eq_refl eq_refl).
  - split.
    + exact (at_rate 15000%N 40320%N 40320%N 4294886655%N
        (ltac:(unfold THRESHOLD_U32_MAX; lia)) eq_refl eq_refl eq_refl).
    + reflexivity.
Qed.
Print Assumptions checked_threshold_window_profiles.

Definition propose_threshold_at_interval (c : account_control) (h ms : N)
    (m : nat) (xs : list (N * bool)) (spendable : bool) : option pending_proposal :=
  match checked_threshold_window h ms, propose_threshold c h m xs spendable with
  | Some (ready, last), Some p =>
      Some (Proposal ready last (prop_epoch p) (prop_gen p) (prop_m p) (prop_members p))
  | _, _ => None
  end.

Theorem propose_threshold_baseline_agrees :
  forall c h m xs spendable, (h + 80640 <= THRESHOLD_U32_MAX)%N ->
    propose_threshold_at_interval c h 15000%N m xs spendable =
    propose_threshold c h m xs spendable.
Proof.
  intros c h m xs spendable H. unfold propose_threshold_at_interval.
  rewrite (proj1 (proj2 (checked_threshold_window_profiles h))).
  assert ((h <=? 4294886655)%N = true) as E
    by (apply N.leb_le; unfold THRESHOLD_U32_MAX in H; lia).
  rewrite E. destruct (propose_threshold c h m xs spendable) as [p|] eqn:P; auto.
  apply propose_threshold_sets_40320_block_delay_and_window in P.
  destruct p. simpl in P. destruct P as [-> ->]. reflexivity.
Qed.
Print Assumptions propose_threshold_baseline_agrees.

Theorem timed_single_key_exit_iff :
  forall c h ms xs spendable,
    (exists p, propose_threshold_at_interval c h ms 0 xs spendable = Some p) <->
    spendable = true /\ mode c = ModeThreshold /\
    (exists pq, xs = [(custody_key c, pq)]) /\
    (ms <= THRESHOLD_U32_MAX /\
     h + effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms +
         effective_timelock_blocks THRESHOLD_WINDOW_BLOCKS ms <= THRESHOLD_U32_MAX)%N.
Proof.
  intros c h ms xs spendable. unfold propose_threshold_at_interval. split.
  - intros [p P].
    destruct (checked_threshold_window h ms) as [[ready last]|] eqn:W; try discriminate.
    destruct (propose_threshold c h 0 xs spendable) as [base|] eqn:B; try discriminate.
    apply propose_single_key_exit_iff in B. apply checked_threshold_window_iff in W.
    destruct W as [M [R [L End]]]. subst last ready. tauto.
  - intros [S [T [X [M End]]]].
    assert (W : checked_threshold_window h ms =
      Some (h + effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms,
            h + effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms +
                effective_timelock_blocks THRESHOLD_WINDOW_BLOCKS ms)%N).
    { apply checked_threshold_window_iff. auto. }
    assert (B : exists p, propose_threshold c h 0 xs spendable = Some p).
    { eexists. apply propose_single_key_exit_iff. repeat split; eauto. }
    destruct B as [p B]. rewrite W, B. eauto.
Qed.
Print Assumptions timed_single_key_exit_iff.

Theorem timed_single_key_apply_iff :
  forall c h ms xs spendable p live now eligible next,
    propose_threshold_at_interval c h ms 0 xs spendable = Some p ->
    (apply_threshold live p now eligible = Some next <->
     (h + effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms <= now <=
      h + effective_timelock_blocks THRESHOLD_DELAY_BLOCKS ms +
          effective_timelock_blocks THRESHOLD_WINDOW_BLOCKS ms)%N /\
     epoch c = epoch live /\ roster_gen c = roster_gen live /\
     eligible = true /\ mode live = ModeThreshold /\
     (exists pq, xs = [(custody_key live, pq)]) /\
     next = (Control (custody_key live) (custody_is_pq live) ModeSingleKey
                     (N.succ (epoch live)) (N.succ (roster_gen live))
                     (session_epoch live) (guardian_gen live), None)).
Proof.
  intros c h ms xs spendable p live now eligible next P.
  unfold propose_threshold_at_interval in P.
  destruct (checked_threshold_window h ms) as [[ready last]|] eqn:W; try discriminate.
  destruct (propose_threshold c h 0 xs spendable) as [base|] eqn:B; try discriminate.
  apply propose_single_key_exit_iff in B. destruct B as [_ [_ [_ ->]]].
  apply checked_threshold_window_iff in W. destruct W as [_ [R [L _]]].
  subst last ready. inversion P; subst p.
  apply apply_single_key_exit_iff. reflexivity.
Qed.
Print Assumptions timed_single_key_apply_iff.

From Coq Require Import Strings.Byte.

Section VerificationScriptV1.
  (* Wire order. The witness proof is an invocation item, outside these bytes. *)
  Definition sa_v1_target : list byte :=
    [x84; x80; x15; x0c; x39; x37; x99; xce; xd5; x3e;
     x53; xc5; xfa; x7e; x7d; x22; xf0; xc3; x8d; x39].

  Definition sa_v1_tail : list byte :=
    [x12; xc0; x15;                            (* PUSH2, PACK, ReadOnly *)
     x0c; x06; x76; x65; x72; x69; x66; x79;  (* PUSHDATA1 "verify" *)
     x0c; x14] ++ sa_v1_target ++
    [x41; x62; x7d; x5b; x52].               (* System.Contract.Call *)

  Definition sa_v1_script (id : list byte) : list byte :=
    x0c :: x14 :: (id ++ sa_v1_tail).

  Definition sa_v1_extract (wire : list byte) := firstn 20 (skipn 2 wire).

  Definition sa_v1_id (id : list byte) : Prop :=
    length id = 20 /\ id <> repeat x00 20.

  (* Slicing is internal. Recognition checks the entire canonical encoding. *)
  Definition sa_v1_recognize (wire : list byte) : option (list byte) :=
    if Nat.eq_dec (length wire) 60 then
      let id := sa_v1_extract wire in
      if list_eq_dec byte_eq_dec id (repeat x00 20) then None
      else if list_eq_dec byte_eq_dec wire (sa_v1_script id) then Some id else None
    else None.

  Theorem sa_v1_script_length :
    forall id, length (sa_v1_script id) = 60 <-> length id = 20.
  Proof.
    intro id. change (2 + length (id ++ sa_v1_tail) = 60 <-> length id = 20).
    rewrite app_length. change (2 + (length id + 38) = 60 <-> length id = 20). lia.
  Qed.

  Theorem sa_v1_extract_exact :
    forall id, length id = 20 -> sa_v1_extract (sa_v1_script id) = id.
  Proof.
    intros id L. change (firstn 20 (id ++ sa_v1_tail) = id).
    rewrite firstn_app, L, Nat.sub_diag, firstn_all2 by lia.
    now rewrite app_nil_r.
  Qed.

  Theorem sa_v1_fixed_call :
    forall id, length id = 20 -> skipn 22 (sa_v1_script id) = sa_v1_tail.
  Proof.
    intros id L. change (skipn 20 (id ++ sa_v1_tail) = sa_v1_tail).
    rewrite skipn_app, L, Nat.sub_diag, skipn_all2 by lia. reflexivity.
  Qed.

  Theorem sa_v1_recognize_exact :
    forall wire id, sa_v1_recognize wire = Some id <->
      sa_v1_id id /\ wire = sa_v1_script id.
  Proof.
    intros wire id. split.
    - unfold sa_v1_recognize.
      destruct (Nat.eq_dec (length wire) 60) as [Size|]; [|discriminate].
      destruct (list_eq_dec byte_eq_dec (sa_v1_extract wire) (repeat x00 20))
        as [|NZ]; [discriminate|].
      destruct (list_eq_dec byte_eq_dec wire (sa_v1_script (sa_v1_extract wire)))
        as [Canonical|]; [|discriminate].
      intro Found. inversion Found; subst id.
      split; [split|]; [apply sa_v1_script_length; now rewrite <- Canonical | exact NZ | exact Canonical].
    - intros [[Size NZ] ->]. unfold sa_v1_recognize.
      rewrite sa_v1_extract_exact by exact Size.
      apply sa_v1_script_length in Size.
      destruct (Nat.eq_dec (length (sa_v1_script id)) 60); [|contradiction].
      destruct (list_eq_dec byte_eq_dec id (repeat x00 20)); [contradiction|].
      destruct (list_eq_dec byte_eq_dec (sa_v1_script id) (sa_v1_script id)); congruence.
  Qed.

  (* After each control change, rebuild from the ID recognized in the previous
     wire bytes. No equality between the old and new script is assumed. *)
  Inductive sa_v1_history (initial : list byte) (c : account_control)
      : list byte -> account_control -> Prop :=
  | V1Start : sa_v1_history initial c initial c
  | V1Append : forall prior mid id next,
      sa_v1_history initial c prior mid ->
      sa_v1_recognize prior = Some id ->
      control_step mid next ->
      sa_v1_history initial c (sa_v1_script id) next.

  Theorem sa_v1_history_exact :
    forall id c wire final, sa_v1_id id ->
      (sa_v1_history (sa_v1_script id) c wire final <->
       wire = sa_v1_script id /\ control_trace c final).
  Proof.
    intros id c wire final Valid. split.
    - intro H. induction H as [|prior mid found next _ [Same Path] Read Step].
      + split; [reflexivity|constructor].
      + apply sa_v1_recognize_exact in Read as [_ Canonical].
        split; [now rewrite <- Canonical|eapply TraceAppend; eassumption].
    - intros [-> Path]. induction Path as [|start mid last _ IH Step].
      + constructor.
      + eapply V1Append; [exact IH| |exact Step].
        apply sa_v1_recognize_exact. now split.
  Qed.

  Corollary sa_v1_rotation_changes_authority :
    forall id st key pq commit eligible signed keys sid gen, sa_v1_id id ->
      sa_v1_history (sa_v1_script id) (st_ctrl st)
        (sa_v1_script id) (st_ctrl (rotate_custody st key pq)) /\
      registered_payment commit eligible signed keys (st_ctrl (rotate_custody st key pq))
        sid (epoch (st_ctrl st)) gen = false.
  Proof.
    intros id st key pq commit eligible signed keys sid gen Valid. split.
    - apply sa_v1_history_exact; [exact Valid|]. split; [reflexivity|].
      eapply TraceAppend; [constructor|apply StepRotate].
    - apply registered_payment_old_epoch_after_rotation.
  Qed.
End VerificationScriptV1.

Print Assumptions sa_v1_script_length.
Print Assumptions sa_v1_extract_exact.
Print Assumptions sa_v1_fixed_call.
Print Assumptions sa_v1_recognize_exact.
Print Assumptions sa_v1_history_exact.
Print Assumptions sa_v1_rotation_changes_authority.
