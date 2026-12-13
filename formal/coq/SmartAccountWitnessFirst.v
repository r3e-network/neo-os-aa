From Coq Require Import Bool.Bool Lists.List Arith.PeanoNat NArith.BinNat Lia.
Import ListNotations.

(* protocol/NEO_SmartAccount_Protocol.md
   Abstract Coq model of SmartAccount Witness-First state invariants:
   - Unified ModeSingleKey (0x00) vs ModeThreshold (compact bitmask 0x02 quorum-authoritative)
   - Atomic rotateCustody epoch advance (zero dual-active window + auto-purges pending 0x58 proposal & invalidates sessions)
   - Block-height native M-of-N threshold lifecycle (40,320-block delay + 40,320-block window + custody spendability guard + cancelThreshold rosterGen advance)
   - Worst-case subquorum expressibility bound across all M-of-N subsets
   - Scoped Session Keys (0x59 / 0x03) locked by epoch, rosterGen, sessionEpoch, revocation tombstones, validUntilBlock, fee cap, and allowedContract
   - Social Recovery (0x5A / 0x5B) with setGuardians/initiateRecovery/cancelRecovery guardianGen monotonicity
   - Post-quantum quorum completeness across both active custody/threshold roster and guardian recovery roster

   Handwritten protocol abstraction only; does not establish compiler/VM/crypto refinement. *)

Definition THRESHOLD_DELAY_BLOCKS : N := 40320%N.
Definition THRESHOLD_WINDOW_BLOCKS : N := 40320%N.
Definition RECOVERY_MIN_DELAY_BLOCKS : N := 40320%N.
Definition RECOVERY_WINDOW_BLOCKS : N := 40320%N.
Definition THRESHOLD_ROSTER_MAX : nat := 10.
Definition GUARDIAN_ROSTER_MAX : nat := 10.
Definition MAX_INVOCATION_BYTES : nat := 67072.
Definition SESSION_DIRECT : nat := 1.
Definition SESSION_GUARD : nat := 2.

Inductive auth_mode := ModeSingleKey | ModeThreshold.

Record account_control := Control {
  custody_key : N;
  custody_is_pq : bool;
  mode : auth_mode;
  epoch : N;
  roster_gen : N;
  session_epoch : N;
  guardian_gen : N;
}.

Record threshold_roster := Roster {
  threshold_m : nat;
  members : list (N * bool); (* (keyHashId, isPq) *)
}.

Record guardian_roster := GuardianRoster {
  guard_m : nat;
  guardians : list (N * bool);
}.

Record pending_proposal := Proposal {
  prop_ready : N;
  prop_end : N;
  prop_epoch : N;
  prop_gen : N;
  prop_m : nat;
  prop_members : list (N * bool);
}.

Record pending_recovery := PendingRecovery {
  rec_target_key : N;
  rec_target_pq : bool;
  rec_ready : N;
  rec_end : N;
  rec_epoch : N;
  rec_guard_gen : N;
}.

Record session_key := SessionKey {
  sess_scope_mode : nat;
  sess_valid_until : N;
  sess_allowed_contract : N;
  sess_max_fee : N;
  sess_epoch : N;
  sess_gen : N;
  sess_session_epoch : N;
}.

Record account_state := State {
  st_ctrl : account_control;
  st_pending : option pending_proposal;
}.

Fixpoint strictly_ascending (xs : list (N * bool)) : bool :=
  match xs with
  | [] => true
  | [_] => true
  | (a, _) :: ((b, _) :: _ as rest) => N.ltb a b && strictly_ascending rest
  end.

Definition valid_roster_dims (m : nat) (xs : list (N * bool)) : bool :=
  (1 <=? m) && (m <=? length xs) && (length xs <=? THRESHOLD_ROSTER_MAX) && strictly_ascending xs.

Definition authorize_single (c : account_control) (signer_key signed_epoch : N) : bool :=
  match mode c with
  | ModeSingleKey => N.eqb (custody_key c) signer_key && N.eqb (epoch c) signed_epoch
  | ModeThreshold => false
  end.

(* Unified Mode-aware governance authorization:
   In ModeSingleKey custody authorizes; in ModeThreshold the M-of-N quorum authorizes exclusively. *)
Definition authorize_admin (c : account_control) (has_quorum has_custody_sig : bool) : bool :=
  match mode c with
  | ModeSingleKey => has_custody_sig
  | ModeThreshold => has_quorum
  end.

Definition classic_count (xs : list (N * bool)) : nat :=
  length (filter (fun p => negb (snd p)) xs).

Definition pq_quorum_complete (c : account_control) (r : threshold_roster) : bool :=
  match mode c with
  | ModeSingleKey => custody_is_pq c
  | ModeThreshold => classic_count (members r) <? threshold_m r
  end.

Definition pq_guardian_complete (g : option guardian_roster) : bool :=
  match g with
  | None => true
  | Some gr => classic_count (guardians gr) <? guard_m gr
  end.

Definition all_classical (signers : list (N * bool)) : bool :=
  forallb (fun p => negb (snd p)) signers.

Definition valid_subquorum_count (m : nat) (signers : list (N * bool)) : bool :=
  m <=? length signers.

Definition rotate_custody (st : account_state) (new_key : N) (new_is_pq : bool) : account_state :=
  let c := st_ctrl st in
  State (Control new_key new_is_pq (mode c) (N.succ (epoch c)) (roster_gen c) (session_epoch c) (guardian_gen c)) None.

(* Exit targets contain just a keyHash on the wire. The model's auxiliary PQ
   annotation cannot replace the classification of the registered custody key. *)
Definition explicit_custody_target (c : account_control) (targets : list (N * bool)) : bool :=
  match mode c, targets with
  | ModeThreshold, [(key, _)] => N.eqb key (custody_key c)
  | _, _ => false
  end.

Definition propose_threshold (c : account_control) (now : N) (new_m : nat) (new_members : list (N * bool))
  (custody_spendable : bool) : option pending_proposal :=
  if (if new_m =? 0 then custody_spendable && explicit_custody_target c new_members
      else valid_roster_dims new_m new_members) then
    Some (Proposal (now + THRESHOLD_DELAY_BLOCKS)%N
                   (now + THRESHOLD_DELAY_BLOCKS + THRESHOLD_WINDOW_BLOCKS)%N
                   (epoch c) (roster_gen c) new_m new_members)
  else None.

Definition propose_threshold_state (st : account_state) (now : N) (new_m : nat) (new_members : list (N * bool))
  (custody_spendable : bool) : option account_state :=
  let c0 := st_ctrl st in
  let c := match st_pending st with
           | None => c0
           | Some _ => Control (custody_key c0) (custody_is_pq c0) (mode c0) (epoch c0) (N.succ (roster_gen c0)) (session_epoch c0) (guardian_gen c0)
           end in
  match propose_threshold c now new_m new_members custody_spendable with
  | Some p => Some (State c (Some p))
  | None => None
  end.

Definition apply_threshold (c : account_control) (p : pending_proposal) (now : N) (custody_spendable : bool)
  : option (account_control * option threshold_roster) :=
  if N.leb (prop_ready p) now && N.leb now (prop_end p) &&
     N.eqb (prop_epoch p) (epoch c) && N.eqb (prop_gen p) (roster_gen c) then
    if prop_m p =? 0 then
      if custody_spendable && explicit_custody_target c (prop_members p) then
        Some (Control (custody_key c) (custody_is_pq c) ModeSingleKey (N.succ (epoch c)) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c), None)
      else None
    else if valid_roster_dims (prop_m p) (prop_members p) then
      Some (Control (custody_key c) (custody_is_pq c) ModeThreshold (N.succ (epoch c)) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c),
            Some (Roster (prop_m p) (prop_members p)))
    else None
  else None.

Definition cancel_threshold (c : account_control) (has_quorum has_custody_sig has_proposal : bool) : option account_control :=
  if has_proposal && authorize_admin c has_quorum has_custody_sig then
    Some (Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c))
  else None.

Definition smart_account_core_id : N := 0%N.

Definition grant_session (c : account_control) (signed_session_epoch : N) (tombstoned : bool)
  (scope_mode : nat) (valid_until allowed_contract max_fee : N) : option session_key :=
  if negb tombstoned &&
     N.eqb signed_session_epoch (session_epoch c) &&
     negb (N.eqb allowed_contract smart_account_core_id) &&
     ((scope_mode =? SESSION_DIRECT) || (scope_mode =? SESSION_GUARD)) then
    Some (SessionKey scope_mode valid_until allowed_contract max_fee (epoch c) (roster_gen c) (session_epoch c))
  else None.

Definition authorize_session (c : account_control) (s : session_key)
  (now tx_valid_until tx_contract tx_fee : N) (signer_scope : nat) : bool :=
  N.eqb (sess_epoch s) (epoch c) &&
  N.eqb (sess_gen s) (roster_gen c) &&
  N.eqb (sess_session_epoch s) (session_epoch c) &&
  negb (N.eqb (sess_allowed_contract s) smart_account_core_id) &&
  N.leb now (sess_valid_until s) &&
  N.leb tx_valid_until (sess_valid_until s) &&
  N.leb tx_fee (sess_max_fee s) &&
  (sess_scope_mode s =? signer_scope) &&
  ((signer_scope =? SESSION_DIRECT) || (signer_scope =? SESSION_GUARD)) &&
  N.eqb tx_contract (sess_allowed_contract s).

Definition revoke_all_sessions (c : account_control) : account_control :=
  Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (N.succ (session_epoch c)) (guardian_gen c).

Definition set_guardians (c : account_control) (signed_guard_gen : N)
  (has_quorum has_custody_sig : bool) (new_m : nat) (new_guardians : list (N * bool))
  : option (account_control * option guardian_roster) :=
  if N.eqb signed_guard_gen (guardian_gen c) && authorize_admin c has_quorum has_custody_sig then
    let next_c := Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (N.succ (guardian_gen c)) in
    if new_m =? 0 then
      match new_guardians with
      | [] => Some (next_c, None)
      | _ => None
      end
    else if valid_roster_dims new_m new_guardians then
      Some (next_c, Some (GuardianRoster new_m new_guardians))
    else None
  else None.

Definition initiate_recovery (c : account_control) (g : guardian_roster) (signed_guard_gen : N)
  (has_guardian_quorum has_pending : bool) (now new_key : N) (new_pq : bool)
  : option (account_control * pending_recovery) :=
  if negb has_pending && N.eqb signed_guard_gen (guardian_gen c) &&
     has_guardian_quorum && valid_roster_dims (guard_m g) (guardians g) then
    let next_gen := N.succ (guardian_gen c) in
    let next_c := Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) next_gen in
    Some (next_c,
          PendingRecovery new_key new_pq
                          (now + RECOVERY_MIN_DELAY_BLOCKS)%N
                          (now + RECOVERY_MIN_DELAY_BLOCKS + RECOVERY_WINDOW_BLOCKS)%N
                          (epoch c) next_gen)
  else None.

Definition cancel_recovery (c : account_control)
  (has_quorum has_custody_sig has_pending : bool) : option account_control :=
  if has_pending && authorize_admin c has_quorum has_custody_sig then
    Some (Control (custody_key c) (custody_is_pq c) (mode c) (epoch c) (roster_gen c) (session_epoch c) (N.succ (guardian_gen c)))
  else None.

Definition finalize_recovery (c : account_control) (r : pending_recovery) (now : N)
  : option account_control :=
  if N.leb (rec_ready r) now && N.leb now (rec_end r) &&
     N.eqb (rec_epoch r) (epoch c) && N.eqb (rec_guard_gen r) (guardian_gen c) then
    Some (Control (rec_target_key r) (rec_target_pq r) ModeSingleKey
                  (N.succ (epoch c)) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c))
  else None.

Definition finalize_recovery_state (st : account_state) (r : pending_recovery) (now : N)
  : option account_state :=
  match finalize_recovery (st_ctrl st) r now with
  | Some c' => Some (State c' None)
  | None => None
  end.

Definition pending_recovery_live (c : account_control) (r : pending_recovery) (now : N) : bool :=
  N.eqb (rec_epoch r) (epoch c) &&
  N.eqb (rec_guard_gen r) (guardian_gen c) &&
  N.leb now (rec_end r).

Definition initiate_recovery_with_existing (c : account_control) (g : guardian_roster)
  (existing : option pending_recovery) (signed_guard_gen : N) (has_guardian_quorum : bool)
  (now new_key : N) (new_pq : bool) : option (account_control * pending_recovery) :=
  let has_live := match existing with
                  | None => false
                  | Some prev => pending_recovery_live c prev now
                  end in
  initiate_recovery c g signed_guard_gen has_guardian_quorum has_live now new_key new_pq.

Definition worst_case_expressible (max_unit_cost overhead m budget : nat) : bool :=
  overhead + m * max_unit_cost <=? budget.

Definition verify_message (c : account_control) (proof_tag : nat) (has_quorum has_custody_sig : bool) : bool :=
  match proof_tag with
  | 0 => match mode c with ModeSingleKey => has_custody_sig | ModeThreshold => negb true end
  | 2 => match mode c with ModeThreshold => has_quorum | ModeSingleKey => false end
  | _ => false
  end.

Inductive scheme_status := StatusReserved | StatusActive | StatusRetiring.

Definition BANNED_SCHEME_FALCON_UNPADDED : nat := 5.

Definition scheme_allows_existing_verify (scheme_id : nat) (status : scheme_status) : bool :=
  negb (scheme_id =? BANNED_SCHEME_FALCON_UNPADDED) &&
  match status with
  | StatusReserved => false
  | StatusActive => true
  | StatusRetiring => true
  end.

Definition scheme_allows_new_adoption (scheme_id : nat) (status : scheme_status) : bool :=
  negb (scheme_id =? BANNED_SCHEME_FALCON_UNPADDED) &&
  match status with
  | StatusActive => true
  | StatusReserved => false
  | StatusRetiring => false
  end.

Definition bootstrap_account (account_id : N) (exists_ctrl exists_reg contract_deployed : bool)
  (init_key : N) (init_pq : bool) (init_scheme : nat) (init_status : scheme_status)
  : option account_control :=
  if negb (N.eqb account_id 0%N) &&
     negb exists_ctrl &&
     negb exists_reg &&
     negb contract_deployed &&
     negb (N.eqb init_key 0%N) &&
     scheme_allows_new_adoption init_scheme init_status then
    Some (Control init_key init_pq ModeSingleKey 1%N 0%N 0%N 0%N)
  else None.

Definition rotate_custody_checked (st : account_state) (new_key : N) (new_is_pq : bool)
  (new_scheme : nat) (new_status : scheme_status) : option account_state :=
  let c := st_ctrl st in
  if negb (N.eqb new_key 0%N) &&
     negb (N.eqb new_key (custody_key c)) &&
     scheme_allows_new_adoption new_scheme new_status then
    Some (rotate_custody st new_key new_is_pq)
  else None.

Record full_account_state := FullState {
  full_ctrl : account_control;
  full_pending : option pending_proposal;
  full_recovery : option pending_recovery;
}.

Definition rotate_custody_full (fst : full_account_state) (new_key : N) (new_pq : bool) : full_account_state :=
  let st' := rotate_custody (State (full_ctrl fst) (full_pending fst)) new_key new_pq in
  FullState (st_ctrl st') None None.

Definition set_guardians_full (fst : full_account_state) (signed_guard_gen : N)
  (has_quorum has_custody_sig : bool) (new_m : nat) (new_guardians : list (N * bool))
  : option (full_account_state * option guardian_roster) :=
  match set_guardians (full_ctrl fst) signed_guard_gen has_quorum has_custody_sig new_m new_guardians with
  | Some (c', g_opt) => Some (FullState c' (full_pending fst) None, g_opt)
  | None => None
  end.

Inductive session_slot := SlotEmpty | SlotTombstone (ep gen se : N) | SlotActive (s : session_key).

Definition session_matches_current_gen (ctrl : account_control) (sk : session_key) : bool :=
  N.eqb (sess_epoch sk) (epoch ctrl) &&
  N.eqb (sess_gen sk) (roster_gen ctrl) &&
  N.eqb (sess_session_epoch sk) (session_epoch ctrl).

Definition grant_session_slot (c : account_control) (slot : session_slot) (signed_session_epoch : N)
  (scope_mode : nat) (valid_until allowed_contract max_fee : N) : option session_slot :=
  let blocked := match slot with
                 | SlotEmpty => false
                 | SlotTombstone ep gen se =>
                     N.eqb ep (epoch c) && N.eqb gen (roster_gen c) && N.eqb se (session_epoch c)
                 | SlotActive prev => session_matches_current_gen c prev
                 end in
  match grant_session c signed_session_epoch blocked scope_mode valid_until allowed_contract max_fee with
  | Some s => Some (SlotActive s)
  | None => None
  end.

Definition revoke_single_session (c : account_control) (_ : session_slot) : session_slot :=
  SlotTombstone (epoch c) (roster_gen c) (session_epoch c).

Definition check_witness_live (ctrl : account_control) (slot : session_slot)
  (live_height calling_contract : N) : bool :=
  match slot with
  | SlotActive sk =>
      session_matches_current_gen ctrl sk &&
      negb (N.eqb (sess_allowed_contract sk) smart_account_core_id) &&
      N.leb live_height (sess_valid_until sk) &&
      N.eqb calling_contract (sess_allowed_contract sk)
  | SlotTombstone ep gen se => false
  | SlotEmpty => false
  end.

Inductive proof_tag := TagSingle | TagBootstrap | TagThreshold | TagSession | TagBootstrapThreshold.

Definition check_witness_live_all
  (ctrl : account_control) (tag : proof_tag)
  (signed_epoch signed_gen : N) (sig_matches_live : bool)
  (slot : session_slot) (live_height calling_contract : N) : bool :=
  match tag with
  | TagSingle =>
      match mode ctrl with
      | ModeSingleKey => N.eqb signed_epoch (epoch ctrl) && N.eqb signed_gen (roster_gen ctrl) && sig_matches_live
      | ModeThreshold => false
      end
  | TagBootstrap =>
      match mode ctrl with
      | ModeSingleKey =>
          N.eqb (epoch ctrl) 1%N && N.eqb (roster_gen ctrl) 0%N &&
          N.eqb signed_epoch 0%N && N.eqb signed_gen 0%N && sig_matches_live
      | ModeThreshold => false
      end
  | TagThreshold =>
      match mode ctrl with
      | ModeThreshold => N.eqb signed_epoch (epoch ctrl) && N.eqb signed_gen (roster_gen ctrl) && sig_matches_live
      | ModeSingleKey => false
      end
  | TagSession =>
      N.eqb signed_epoch (epoch ctrl) && N.eqb signed_gen (roster_gen ctrl) &&
      check_witness_live ctrl slot live_height calling_contract && sig_matches_live
  | TagBootstrapThreshold =>
      match mode ctrl with
      | ModeThreshold =>
          N.eqb (epoch ctrl) 1%N && N.eqb (roster_gen ctrl) 1%N &&
          N.eqb signed_epoch 0%N && N.eqb signed_gen 0%N && sig_matches_live
      | ModeSingleKey => false
      end
  end.

Definition authorize_admin_witness_first
  (ctrl : account_control) (is_entry_caller is_oracle : bool)
  (tag : proof_tag) (signed_epoch signed_gen : N) (sig_matches_live : bool)
  (slot : session_slot) (live_height calling_contract : N) (witness_scope_ok : bool) : bool :=
  is_entry_caller &&
  negb is_oracle &&
  witness_scope_ok &&
  match tag, mode ctrl with
  | TagSingle, ModeSingleKey => true
  | TagBootstrap, ModeSingleKey => true
  | TagThreshold, ModeThreshold => true
  | TagBootstrapThreshold, ModeThreshold => true
  | _, _ => false
  end &&
  check_witness_live_all ctrl tag signed_epoch signed_gen sig_matches_live slot live_height calling_contract.

Definition apply_threshold_full (fst : full_account_state) (p : pending_proposal) (now : N) (custody_spendable : bool)
  : option (full_account_state * option threshold_roster) :=
  match apply_threshold (full_ctrl fst) p now custody_spendable with
  | Some (c', r_opt) => Some (FullState c' None None, r_opt)
  | None => None
  end.

Definition MAX_VERIFICATION_GAS_DATOSHI : N := 150000000%N.

Fixpoint sum_witness_gas (costs : list N) : N :=
  match costs with
  | [] => 0%N
  | x :: xs => (x + sum_witness_gas xs)%N
  end.

Definition multi_witness_within_gas_ceiling (costs : list N) : bool :=
  N.leb (sum_witness_gas costs) MAX_VERIFICATION_GAS_DATOSHI.

Definition MAX_CONDITION_DEPTH : nat := 3.

Inductive witness_cond : Type :=
  | WcBool (b : bool)
  | WcEntry
  | WcScriptHash (h : N)
  | WcCalledBy (h : N)
  | WcGroup (g : N)
  | WcCalledByGroup (g : N)
  | WcNot (inner : witness_cond)
  | WcAnd (l r : witness_cond)
  | WcOr (l r : witness_cond).

Inductive witness_rule_action : Type := WrAllow | WrDeny.

Record witness_rule := MkWitnessRule {
  wr_action : witness_rule_action;
  wr_cond : witness_cond;
}.

Fixpoint eval_witness_cond (cur_h caller_h : N) (is_entry : bool) (grp_h caller_grp_h : N) (wc : witness_cond) : bool :=
  match wc with
  | WcBool b => b
  | WcEntry => is_entry
  | WcScriptHash h => N.eqb cur_h h
  | WcCalledBy h => N.eqb caller_h h
  | WcGroup g => N.eqb grp_h g
  | WcCalledByGroup g => N.eqb caller_grp_h g
  | WcNot inner => negb (eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h inner)
  | WcAnd l r => eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h l && eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h r
  | WcOr l r => eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h l || eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h r
  end.

Fixpoint eval_witness_rules (cur_h caller_h : N) (is_entry : bool) (grp_h caller_grp_h : N) (rules : list witness_rule) : bool :=
  match rules with
  | [] => false
  | rw :: rest =>
      if eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h (wr_cond rw) then
        match wr_action rw with
        | WrAllow => true
        | WrDeny => false
        end
      else eval_witness_rules cur_h caller_h is_entry grp_h caller_grp_h rest
  end.

Fixpoint cond_enforces_boundary (req_caller : bool) (target_h : N) (wc : witness_cond) : bool :=
  match wc with
  | WcScriptHash h => if req_caller then false else N.eqb h target_h
  | WcCalledBy h => if req_caller then N.eqb h target_h else false
  | WcAnd l r => cond_enforces_boundary req_caller target_h l || cond_enforces_boundary req_caller target_h r
  | WcOr l r => cond_enforces_boundary req_caller target_h l && cond_enforces_boundary req_caller target_h r
  | WcBool _ | WcEntry | WcGroup _ | WcCalledByGroup _ | WcNot _ => false
  end.

Fixpoint cond_depth (wc : witness_cond) : nat :=
  match wc with
  | WcNot inner => S (cond_depth inner)
  | WcAnd l r | WcOr l r => S (Nat.max (cond_depth l) (cond_depth r))
  | _ => 1
  end.

Fixpoint rules_all_allow_sound (req_caller : bool) (target_h : N) (rules : list witness_rule) : bool :=
  match rules with
  | [] => true
  | rw :: rest =>
      match wr_action rw with
      | WrDeny => rules_all_allow_sound req_caller target_h rest
      | WrAllow => cond_enforces_boundary req_caller target_h (wr_cond rw) && rules_all_allow_sound req_caller target_h rest
      end
  end.

Definition sound_session_rules (req_caller : bool) (target_h : N) (rules : list witness_rule) : bool :=
  existsb (fun rw => match wr_action rw with WrAllow => true | WrDeny => false end) rules &&
  rules_all_allow_sound req_caller target_h rules.

Definition resolve_declarative_scheme_status (sid : nat) (act_opt ret_opt : option N) (now : N) : scheme_status :=
  if (sid =? 0) || (sid =? BANNED_SCHEME_FALCON_UNPADDED) then StatusReserved
  else match act_opt with
       | None => StatusReserved
       | Some ha =>
           if N.leb ha now then
             match ret_opt with
             | Some hr => if N.leb hr now then StatusRetiring else StatusActive
             | None => StatusActive
             end
           else StatusReserved
       end.

Definition effective_pq_member (is_pq : bool) (status : scheme_status) : bool :=
  match status with
  | StatusActive => is_pq
  | StatusReserved | StatusRetiring => false
  end.

Definition effective_classic_count (xs : list (bool * scheme_status)) : nat :=
  length (filter (fun p => negb (effective_pq_member (fst p) (snd p))) xs).

Definition BASELINE_MS_PER_BLOCK : N := 15000%N.

Definition effective_timelock_blocks (base_blocks ms_per_block : N) : N :=
  let eff_ms := if (ms_per_block =? 0)%N then BASELINE_MS_PER_BLOCK else ms_per_block in
  let scaled := ((base_blocks * BASELINE_MS_PER_BLOCK + eff_ms - 1) / eff_ms)%N in
  N.max base_blocks scaled.

Definition get_recovery_view (ctrl_opt : option account_control) (g_opt : option guardian_roster) (rec_opt : option pending_recovery)
  : option (nat * N * list (N * bool) * option pending_recovery) :=
  let view_present :=
    match ctrl_opt, g_opt, rec_opt with
    | None, None, None => false
    | Some _, None, None => true
    | _, _, _ => true
    end in
  if view_present then
    let m := match g_opt with Some g => guard_m g | None => 0 end in
    let ggen := match ctrl_opt with Some c => guardian_gen c | None => 0%N end in
    let gs := match g_opt with Some g => guardians g | None => [] end in
    Some (m, ggen, gs, rec_opt)
  else None.

Definition effective_pq_quorum_complete (m : nat) (xs : list (bool * scheme_status)) : bool :=
  effective_classic_count xs <? m.

Definition layer0_pq_active (h_pq now : N) : bool :=
  N.leb h_pq now.

(* REQ-SA-ACT-001. Disabled and invalid configurations have no usable height. *)
Definition smartaccount_activation_height (h_pq : option N) (enabled : bool)
    (explicit : option N) : option N :=
  match h_pq, enabled with
  | Some pq, true =>
      let h := match explicit with Some sa => sa | None => pq end in
      if layer0_pq_active pq h then Some h else None
  | _, _ => None
  end.

(* For a recognized 60-byte proxy. Some p denotes committed state at p
   containing the service. A cached header alone supplies no such state. *)
Definition proxy60_entry_available (h_pq : option N) (enabled : bool)
    (explicit : option N) (candidate : N) (deployed_parent : option N) : bool :=
  match deployed_parent, smartaccount_activation_height h_pq enabled explicit with
  | Some p, Some h => N.leb h candidate && N.eqb (N.succ p) candidate
  | _, _ => false
  end.

Record scheme_key_pair := SchemeKey {
  sk_scheme : nat;
  sk_raw_pk : N;
}.

Definition unified_key_hash_eqb (a b : scheme_key_pair) : bool :=
  (sk_scheme a =? sk_scheme b) && N.eqb (sk_raw_pk a) (sk_raw_pk b).

Definition bootstrap_threshold_account (account_id : N) (exists_ctrl exists_reg contract_deployed : bool)
  (init_m : nat) (init_members : list (N * bool)) (all_members_active : bool)
  : option (account_control * threshold_roster) :=
  if negb (N.eqb account_id 0%N) &&
     negb exists_ctrl &&
     negb exists_reg &&
     negb contract_deployed &&
     valid_roster_dims init_m init_members &&
     all_members_active then
    match init_members with
    | (fallback_k, fallback_pq) :: _ =>
        Some (Control fallback_k fallback_pq ModeThreshold 1%N 1%N 0%N 0%N,
              Roster init_m init_members)
    | [] => None
    end
  else None.

Definition valid_mode_roster_pair (c : account_control) (r_opt : option threshold_roster) : bool :=
  match mode c, r_opt with
  | ModeSingleKey, None => true
  | ModeThreshold, Some r => valid_roster_dims (threshold_m r) (members r)
  | _, _ => false
  end.

Theorem rotation_invalidates_previous_key_and_epoch :
  forall st new_key new_pq old_key,
    old_key <> new_key ->
    let c' := st_ctrl (rotate_custody st new_key new_pq) in
    authorize_single c' old_key (N.succ (epoch (st_ctrl st))) = false /\
    authorize_single c' new_key (epoch (st_ctrl st)) = false.
Proof.
  intros st new_key new_pq old_key Hneq c'.
  unfold c', authorize_single, rotate_custody; simpl.
  destruct (mode (st_ctrl st)); split; try reflexivity; rewrite andb_false_iff.
  - left. apply N.eqb_neq. congruence.
  - right. apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (epoch (st_ctrl st)) Heq).
Qed.
Print Assumptions rotation_invalidates_previous_key_and_epoch.

Theorem rotation_purges_pending_proposal :
  forall st new_key new_pq,
    st_pending (rotate_custody st new_key new_pq) = None.
Proof.
  intros st new_key new_pq. reflexivity.
Qed.
Print Assumptions rotation_purges_pending_proposal.

Theorem threshold_mode_rejects_single_key_proof :
  forall c k e,
    mode c = ModeThreshold ->
    authorize_single c k e = false.
Proof.
  intros c k e Hmode. unfold authorize_single. rewrite Hmode. reflexivity.
Qed.
Print Assumptions threshold_mode_rejects_single_key_proof.

Theorem threshold_mode_admin_requires_quorum :
  forall c hq hc,
    mode c = ModeThreshold ->
    (authorize_admin c hq hc = true <-> hq = true).
Proof.
  intros c hq hc Hmode. unfold authorize_admin. rewrite Hmode. split; auto.
Qed.
Print Assumptions threshold_mode_admin_requires_quorum.

Theorem explicit_custody_target_iff :
  forall c xs, explicit_custody_target c xs = true <->
    mode c = ModeThreshold /\ exists pq, xs = [(custody_key c, pq)].
Proof.
  intros c xs. unfold explicit_custody_target.
  destruct (mode c); [split; [discriminate | intros [H _]; discriminate] |].
  destruct xs as [|[key pq] [|other tail]].
  - split; [discriminate | intros [_ [b H]]; discriminate].
  - rewrite N.eqb_eq. split.
    + intros ->. split; [reflexivity | now exists pq].
    + intros [_ [b H]]. now inversion H.
  - split; [discriminate | intros [_ [b H]]; discriminate].
Qed.
Print Assumptions explicit_custody_target_iff.

Theorem propose_single_key_exit_iff :
  forall c now xs spendable p,
    propose_threshold c now 0 xs spendable = Some p <->
    spendable = true /\ mode c = ModeThreshold /\ (exists pq, xs = [(custody_key c, pq)]) /\
    p = Proposal (now + THRESHOLD_DELAY_BLOCKS)%N
                 (now + THRESHOLD_DELAY_BLOCKS + THRESHOLD_WINDOW_BLOCKS)%N
                 (epoch c) (roster_gen c) 0 xs.
Proof.
  intros c now xs spendable p.
  unfold propose_threshold. rewrite Nat.eqb_refl.
  destruct (spendable && explicit_custody_target c xs) eqn:H.
  - apply andb_true_iff in H as [Hs Ht]. apply explicit_custody_target_iff in Ht as [Hm Hx].
    split; [intro E; inversion E; subst; auto | intros [_ [_ [_ ->]]]; reflexivity].
  - split; [discriminate | intros [Hs [Hm [Hx _]]]].
    assert (explicit_custody_target c xs = true) as Ht by (apply explicit_custody_target_iff; auto).
    rewrite Hs, Ht in H. discriminate.
Qed.
Print Assumptions propose_single_key_exit_iff.

Theorem apply_single_key_exit_iff :
  forall c p now spendable next,
    prop_m p = 0 ->
    (apply_threshold c p now spendable = Some next <->
     (prop_ready p <= now <= prop_end p)%N /\ prop_epoch p = epoch c /\ prop_gen p = roster_gen c /\
     spendable = true /\ mode c = ModeThreshold /\
     (exists pq, prop_members p = [(custody_key c, pq)]) /\
     next = (Control (custody_key c) (custody_is_pq c) ModeSingleKey
                     (N.succ (epoch c)) (N.succ (roster_gen c)) (session_epoch c) (guardian_gen c), None)).
Proof.
  intros c p now spendable next Hm.
  assert (guard : forall (b : bool) (value : option (account_control * option threshold_roster)),
    (if b then value else None) = Some next <-> b = true /\ value = Some next).
  { intros [] value; simpl; intuition congruence. }
  unfold apply_threshold. rewrite Hm, Nat.eqb_refl, guard, guard.
  repeat rewrite andb_true_iff. rewrite !N.leb_le, !N.eqb_eq, explicit_custody_target_iff.
  intuition congruence.
Qed.
Print Assumptions apply_single_key_exit_iff.

Theorem propose_threshold_sets_40320_block_delay_and_window :
  forall c now m xs spendable p,
    propose_threshold c now m xs spendable = Some p ->
    prop_ready p = (now + 40320)%N /\ prop_end p = (now + 80640)%N.
Proof.
  intros c now m xs spendable p Hp.
  unfold propose_threshold, THRESHOLD_DELAY_BLOCKS, THRESHOLD_WINDOW_BLOCKS in Hp.
  destruct (if m =? 0 then spendable && explicit_custody_target c xs else valid_roster_dims m xs); try discriminate.
  inversion Hp; simpl; split; try reflexivity; rewrite <- N.add_assoc; reflexivity.
Qed.
Print Assumptions propose_threshold_sets_40320_block_delay_and_window.

Theorem apply_threshold_requires_ready_and_unexpired_window :
  forall c p now spendable next,
    apply_threshold c p now spendable = Some next ->
    (prop_ready p <= now)%N /\ (now <= prop_end p)%N /\ prop_epoch p = epoch c /\ prop_gen p = roster_gen c.
Proof.
  intros c p now spendable next H.
  unfold apply_threshold in H.
  destruct (N.leb (prop_ready p) now && N.leb now (prop_end p) &&
            N.eqb (prop_epoch p) (epoch c) && N.eqb (prop_gen p) (roster_gen c)) eqn:Hcond;
    try discriminate.
  repeat rewrite andb_true_iff in Hcond.
  destruct Hcond as (((H1 & H2) & H3) & H4).
  rewrite N.leb_le in H1, H2. rewrite N.eqb_eq in H3, H4.
  auto.
Qed.
Print Assumptions apply_threshold_requires_ready_and_unexpired_window.

Theorem apply_threshold_rejected_before_ready_height :
  forall c p now spendable,
    (now < prop_ready p)%N ->
    apply_threshold c p now spendable = None.
Proof.
  intros c p now spendable Hlt.
  unfold apply_threshold.
  assert (Hfalse : N.leb (prop_ready p) now = false) by (apply N.leb_gt; exact Hlt).
  rewrite Hfalse. reflexivity.
Qed.
Print Assumptions apply_threshold_rejected_before_ready_height.

Theorem cancel_threshold_in_single_mode_requires_custody_and_bumps_gen :
  forall c hp hq hc,
    mode c = ModeSingleKey ->
    (exists c', cancel_threshold c hq hc hp = Some c' /\ roster_gen c' = N.succ (roster_gen c)) <->
    (hp = true /\ hc = true).
Proof.
  intros c hp hq hc Hmode.
  unfold cancel_threshold, authorize_admin. rewrite Hmode.
  destruct hp, hc; simpl; split; intro H.
  - split; reflexivity.
  - eexists. split; reflexivity.
  - destruct H as (c' & Hsome & _); discriminate.
  - destruct H as (_ & Hc); discriminate.
  - destruct H as (c' & Hsome & _); discriminate.
  - destruct H as (Hp & _); discriminate.
  - destruct H as (c' & Hsome & _); discriminate.
  - destruct H as (Hp & _); discriminate.
Qed.
Print Assumptions cancel_threshold_in_single_mode_requires_custody_and_bumps_gen.

Theorem cancel_threshold_blocks_stale_proposal_apply :
  forall c p hq hc c' future_h spendable,
    prop_gen p = roster_gen c ->
    cancel_threshold c hq hc true = Some c' ->
    apply_threshold c' p future_h spendable = None.
Proof.
  intros c p hq hc c' future_h spendable Hgen Hcan.
  unfold cancel_threshold in Hcan; simpl in Hcan.
  destruct (authorize_admin c hq hc); try discriminate.
  inversion Hcan; subst; clear Hcan.
  unfold apply_threshold; simpl.
  rewrite Hgen.
  assert (Hneq : N.eqb (roster_gen c) (N.succ (roster_gen c)) = false).
  { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (roster_gen c) (eq_sym Heq)). }
  rewrite Hneq. rewrite andb_false_r. reflexivity.
Qed.
Print Assumptions cancel_threshold_blocks_stale_proposal_apply.

Theorem pq_quorum_blocks_classic_forgery :
  forall c r signers,
    mode c = ModeThreshold ->
    pq_quorum_complete c r = true ->
    all_classical signers = true ->
    NoDup signers ->
    incl signers (members r) ->
    valid_subquorum_count (threshold_m r) signers = false.
Proof.
  intros c r signers Hmode Hpq Hclassic Hnodup Hincl.
  unfold pq_quorum_complete in Hpq. rewrite Hmode in Hpq.
  rewrite Nat.ltb_lt in Hpq.
  assert (Hsub : incl signers (filter (fun p => negb (snd p)) (members r))).
  {
    intros s Hs. apply filter_In. split; [apply Hincl; exact Hs|].
    unfold all_classical in Hclassic. rewrite forallb_forall in Hclassic.
    apply Hclassic; exact Hs.
  }
  pose proof (NoDup_incl_length Hnodup Hsub) as Hlen.
  unfold classic_count in Hpq.
  unfold valid_subquorum_count.
  apply Nat.leb_gt.
  eapply Nat.le_lt_trans; [exact Hlen | exact Hpq].
Qed.
Print Assumptions pq_quorum_blocks_classic_forgery.

Theorem pq_guardian_quorum_blocks_classic_recovery_takeover :
  forall gr signers,
    pq_guardian_complete (Some gr) = true ->
    all_classical signers = true ->
    NoDup signers ->
    incl signers (guardians gr) ->
    valid_subquorum_count (guard_m gr) signers = false.
Proof.
  intros gr signers Hpq Hclassic Hnodup Hincl.
  unfold pq_guardian_complete in Hpq.
  rewrite Nat.ltb_lt in Hpq.
  assert (Hsub : incl signers (filter (fun p => negb (snd p)) (guardians gr))).
  {
    intros s Hs. apply filter_In. split; [apply Hincl; exact Hs|].
    unfold all_classical in Hclassic. rewrite forallb_forall in Hclassic.
    apply Hclassic; exact Hs.
  }
  pose proof (NoDup_incl_length Hnodup Hsub) as Hlen.
  unfold classic_count in Hpq.
  unfold valid_subquorum_count.
  apply Nat.leb_gt.
  eapply Nat.le_lt_trans; [exact Hlen | exact Hpq].
Qed.
Print Assumptions pq_guardian_quorum_blocks_classic_recovery_takeover.

Theorem session_key_scoped_and_invalidated_on_rotation :
  forall st new_key new_pq s now tx_v tx_c tx_fee signer_scope,
    sess_epoch s = epoch (st_ctrl st) ->
    authorize_session (st_ctrl (rotate_custody st new_key new_pq)) s now tx_v tx_c tx_fee signer_scope = false.
Proof.
  intros st new_key new_pq s now tx_v tx_c tx_fee signer_scope Hsame.
  unfold authorize_session, rotate_custody; simpl.
  rewrite Hsame.
  assert (Hneq : N.eqb (epoch (st_ctrl st)) (N.succ (epoch (st_ctrl st))) = false).
  { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (epoch (st_ctrl st)) (eq_sym Heq)). }
  rewrite Hneq. reflexivity.
Qed.
Print Assumptions session_key_scoped_and_invalidated_on_rotation.

Theorem worst_case_expressibility_bounds_every_subquorum :
  forall max_unit overhead m budget subset_cost,
    worst_case_expressible max_unit overhead m budget = true ->
    subset_cost <= overhead + m * max_unit ->
    subset_cost <= budget.
Proof.
  intros max_unit overhead m budget subset_cost Hexp Hsub.
  unfold worst_case_expressible in Hexp.
  apply Nat.leb_le in Hexp.
  lia.
Qed.
Print Assumptions worst_case_expressibility_bounds_every_subquorum.

Theorem session_enforces_scope_mode_and_fee_cap :
  forall c s now tx_v tx_c tx_fee signer_scope,
    authorize_session c s now tx_v tx_c tx_fee signer_scope = true ->
    sess_allowed_contract s <> smart_account_core_id /\
    (now <= sess_valid_until s)%N /\
    (tx_v <= sess_valid_until s)%N /\
    (tx_fee <= sess_max_fee s)%N /\
    sess_scope_mode s = signer_scope /\
    sess_session_epoch s = session_epoch c.
Proof.
  intros c s now tx_v tx_c tx_fee signer_scope H.
  unfold authorize_session in H.
  repeat rewrite andb_true_iff in H.
  destruct H as (((((((((_ & _) & Hse) & Hcore) & Hnow) & Htxv) & Hfee) & Hsc) & _) & _).
  rewrite negb_true_iff, N.eqb_neq in Hcore.
  apply N.leb_le in Hnow.
  apply N.leb_le in Htxv.
  apply N.leb_le in Hfee.
  apply Nat.eqb_eq in Hsc.
  apply N.eqb_eq in Hse.
  repeat split; assumption.
Qed.
Print Assumptions session_enforces_scope_mode_and_fee_cap.

Theorem revoke_all_sessions_invalidates_prior_sessions :
  forall c s now tx_v tx_c tx_fee signer_scope,
    sess_session_epoch s = session_epoch c ->
    authorize_session (revoke_all_sessions c) s now tx_v tx_c tx_fee signer_scope = false.
Proof.
  intros c s now tx_v tx_c tx_fee signer_scope Hsame.
  unfold authorize_session, revoke_all_sessions; simpl.
  rewrite Hsame.
  assert (Hneq : N.eqb (session_epoch c) (N.succ (session_epoch c)) = false).
  { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (session_epoch c) (eq_sym Heq)). }
  rewrite Hneq. rewrite !andb_false_r, andb_false_l. reflexivity.
Qed.
Print Assumptions revoke_all_sessions_invalidates_prior_sessions.

Theorem grant_session_rejects_stale_session_epoch_and_tombstone :
  forall c sc vu ac mf,
    grant_session (revoke_all_sessions c) (session_epoch c) false sc vu ac mf = None /\
    grant_session c (session_epoch c) true sc vu ac mf = None.
Proof.
  intros c sc vu ac mf.
  split.
  - unfold grant_session, revoke_all_sessions; simpl.
    assert (Hneq : N.eqb (session_epoch c) (N.succ (session_epoch c)) = false).
    { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (session_epoch c) (eq_sym Heq)). }
    rewrite Hneq; simpl; reflexivity.
  - unfold grant_session; simpl; reflexivity.
Qed.
Print Assumptions grant_session_rejects_stale_session_epoch_and_tombstone.

Theorem set_guardians_binds_and_advances_guardian_gen :
  forall c g_gen hq hc m gs c' out hq2 hc2 m2 gs2,
    set_guardians c g_gen hq hc m gs = Some (c', out) ->
    g_gen = guardian_gen c /\
    guardian_gen c' = N.succ (guardian_gen c) /\
    set_guardians c' g_gen hq2 hc2 m2 gs2 = None.
Proof.
  intros c g_gen hq hc m gs c' out hq2 hc2 m2 gs2 Hsg.
  unfold set_guardians in Hsg.
  destruct (N.eqb g_gen (guardian_gen c) && authorize_admin c hq hc) eqn:Hauth; try discriminate.
  rewrite andb_true_iff in Hauth. destruct Hauth as (Hgen & _).
  apply N.eqb_eq in Hgen. subst g_gen.
  destruct (m =? 0); [destruct gs; try discriminate | destruct (valid_roster_dims m gs); try discriminate];
  inversion Hsg; subst; clear Hsg; simpl; repeat split; try reflexivity;
  unfold set_guardians; simpl;
  assert (Hneq : N.eqb (guardian_gen c) (N.succ (guardian_gen c)) = false)
    by (apply N.eqb_neq; intro Heq; exact (N.neq_succ_diag_l (guardian_gen c) (eq_sym Heq)));
  rewrite Hneq; simpl; reflexivity.
Qed.
Print Assumptions set_guardians_binds_and_advances_guardian_gen.

Theorem recovery_delay_and_cancel_prevents_replay_at_any_future_height :
  forall c g hq hc now k pq c1 r c2 future_h,
    initiate_recovery c g (guardian_gen c) hq false now k pq = Some (c1, r) ->
    cancel_recovery c1 hq hc true = Some c2 ->
    rec_ready r = (now + 40320)%N /\
    finalize_recovery c2 r future_h = None.
Proof.
  intros c g hq hc now k pq c1 r c2 future_h Hinit Hcan.
  unfold initiate_recovery, RECOVERY_MIN_DELAY_BLOCKS in Hinit.
  rewrite N.eqb_refl in Hinit.
  destruct (negb false && true && hq && valid_roster_dims (guard_m g) (guardians g)) eqn:Hi; try discriminate.
  inversion Hinit; subst; clear Hinit.
  unfold cancel_recovery in Hcan.
  destruct (true && authorize_admin _ hq hc) eqn:Hc; try discriminate.
  inversion Hcan; subst; clear Hcan.
  split; [reflexivity|].
  unfold finalize_recovery.
  cbn [rec_guard_gen guardian_gen].
  assert (Hneq : N.eqb (N.succ (guardian_gen c)) (N.succ (N.succ (guardian_gen c))) = false).
  { apply N.eqb_neq. lia. }
  rewrite Hneq. rewrite andb_false_r. reflexivity.
Qed.
Print Assumptions recovery_delay_and_cancel_prevents_replay_at_any_future_height.

Theorem initiate_recovery_advances_guardian_gen_preventing_replay :
  forall c g hq now k pq c1 r future_h k2 pq2,
    initiate_recovery c g (guardian_gen c) hq false now k pq = Some (c1, r) ->
    initiate_recovery c1 g (guardian_gen c) hq false future_h k2 pq2 = None.
Proof.
  intros c g hq now k pq c1 r future_h k2 pq2 Hinit.
  unfold initiate_recovery in Hinit.
  rewrite N.eqb_refl in Hinit.
  destruct (negb false && true && hq && valid_roster_dims (guard_m g) (guardians g)) eqn:Hok; try discriminate.
  inversion Hinit; subst; clear Hinit.
  unfold initiate_recovery.
  assert (Hneq : N.eqb (guardian_gen c) (guardian_gen {| custody_key := custody_key c; custody_is_pq := custody_is_pq c; mode := mode c; epoch := epoch c; roster_gen := roster_gen c; session_epoch := session_epoch c; guardian_gen := N.succ (guardian_gen c) |}) = false).
  { apply N.eqb_neq. cbn [guardian_gen]. lia. }
  rewrite Hneq. reflexivity.
Qed.
Print Assumptions initiate_recovery_advances_guardian_gen_preventing_replay.

Theorem finalize_recovery_resets_mode_and_advances_epoch :
  forall c r now c',
    finalize_recovery c r now = Some c' ->
    (rec_ready r <= now)%N /\ (now <= rec_end r)%N /\
    mode c' = ModeSingleKey /\ epoch c' = N.succ (epoch c) /\ roster_gen c' = N.succ (roster_gen c).
Proof.
  intros c r now c' H.
  unfold finalize_recovery in H.
  destruct (N.leb (rec_ready r) now && N.leb now (rec_end r) &&
            N.eqb (rec_epoch r) (epoch c) && N.eqb (rec_guard_gen r) (guardian_gen c)) eqn:Hcond;
    try discriminate.
  repeat rewrite andb_true_iff in Hcond.
  destruct Hcond as (((H1 & H2) & _) & _).
  apply N.leb_le in H1. apply N.leb_le in H2.
  inversion H; subst; simpl.
  auto.
Qed.
Print Assumptions finalize_recovery_resets_mode_and_advances_epoch.

Theorem session_key_cannot_authorize_message :
  forall c hq hc,
    verify_message c 3 hq hc = false.
Proof.
  intros c hq hc. reflexivity.
Qed.
Print Assumptions session_key_cannot_authorize_message.

Theorem disable_threshold_requires_spendable_custody :
  forall c p now,
    prop_m p = 0 ->
    apply_threshold c p now false = None.
Proof.
  intros c p now Hm0.
  unfold apply_threshold.
  destruct (N.leb (prop_ready p) now && N.leb now (prop_end p) &&
            N.eqb (prop_epoch p) (epoch c) && N.eqb (prop_gen p) (roster_gen c));
    [rewrite Hm0; simpl; reflexivity | reflexivity].
Qed.
Print Assumptions disable_threshold_requires_spendable_custody.

Theorem propose_threshold_overwrite_bumps_gen_and_invalidates_prior_proposal :
  forall c old_p now new_m new_members can_propose st' future_h spendable,
    prop_gen old_p = roster_gen c ->
    propose_threshold_state (State c (Some old_p)) now new_m new_members can_propose = Some st' ->
    roster_gen (st_ctrl st') = N.succ (roster_gen c) /\
    apply_threshold (st_ctrl st') old_p future_h spendable = None.
Proof.
  intros c old_p now new_m new_members can_propose st' future_h spendable Hgen Hprop.
  unfold propose_threshold_state in Hprop; simpl in Hprop.
  destruct (propose_threshold _ now new_m new_members can_propose) eqn:Hp; try discriminate.
  inversion Hprop; subst; clear Hprop; simpl.
  split; [reflexivity|].
  unfold apply_threshold; simpl.
  rewrite Hgen.
  assert (Hneq : N.eqb (roster_gen c) (N.succ (roster_gen c)) = false).
  { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (roster_gen c) (eq_sym Heq)). }
  rewrite Hneq. rewrite andb_false_r. reflexivity.
Qed.
Print Assumptions propose_threshold_overwrite_bumps_gen_and_invalidates_prior_proposal.

Theorem threshold_gen_advance_invalidates_prior_sessions :
  forall c p now spendable c_app r_opt hq hc c_can s h tx_v tx_c tx_fee signer_scope,
    sess_gen s = roster_gen c ->
    apply_threshold c p now spendable = Some (c_app, r_opt) ->
    cancel_threshold c hq hc true = Some c_can ->
    authorize_session c_app s h tx_v tx_c tx_fee signer_scope = false /\
    authorize_session c_can s h tx_v tx_c tx_fee signer_scope = false.
Proof.
  intros c p now spendable c_app r_opt hq hc c_can s h tx_v tx_c tx_fee signer_scope Hgen Happ Hcan.
  assert (Hneq : N.eqb (roster_gen c) (N.succ (roster_gen c)) = false).
  { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (roster_gen c) (eq_sym Heq)). }
  split.
  - unfold apply_threshold in Happ.
    destruct (N.leb (prop_ready p) now && N.leb now (prop_end p) &&
              N.eqb (prop_epoch p) (epoch c) && N.eqb (prop_gen p) (roster_gen c)); try discriminate.
    destruct (prop_m p =? 0);
      [destruct (spendable && explicit_custody_target c (prop_members p)); try discriminate |
       destruct (valid_roster_dims (prop_m p) (prop_members p)); try discriminate];
      inversion Happ; subst; clear Happ;
      unfold authorize_session; simpl; rewrite Hgen, Hneq; rewrite andb_false_r; simpl; reflexivity.
  - unfold cancel_threshold in Hcan; simpl in Hcan.
    destruct (authorize_admin c hq hc); try discriminate.
    inversion Hcan; subst; clear Hcan.
    unfold authorize_session; simpl; rewrite Hgen, Hneq; rewrite andb_false_r; simpl; reflexivity.
Qed.
Print Assumptions threshold_gen_advance_invalidates_prior_sessions.

Theorem finalize_recovery_invalidates_prior_sessions_and_purges_pending :
  forall st r now st' s h tx_v tx_c tx_fee signer_scope,
    sess_epoch s = epoch (st_ctrl st) ->
    finalize_recovery_state st r now = Some st' ->
    st_pending st' = None /\
    authorize_session (st_ctrl st') s h tx_v tx_c tx_fee signer_scope = false.
Proof.
  intros st r now st' s h tx_v tx_c tx_fee signer_scope Hsess Hfin.
  unfold finalize_recovery_state in Hfin.
  destruct (finalize_recovery (st_ctrl st) r now) as [c'|] eqn:Hr; try discriminate.
  inversion Hfin; subst; clear Hfin; simpl.
  split; [reflexivity|].
  pose proof (finalize_recovery_resets_mode_and_advances_epoch (st_ctrl st) r now c' Hr) as (_ & _ & _ & Hep & _).
  unfold authorize_session.
  rewrite Hsess, Hep.
  assert (Hneq : N.eqb (epoch (st_ctrl st)) (N.succ (epoch (st_ctrl st))) = false).
  { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (epoch (st_ctrl st)) (eq_sym Heq)). }
  rewrite Hneq; simpl; reflexivity.
Qed.
Print Assumptions finalize_recovery_invalidates_prior_sessions_and_purges_pending.

Theorem expired_recovery_replaceable_only_with_fresh_guardian_gen :
  forall c g prev signed_gen hq now k pq,
    (pending_recovery_live c prev now = true ->
     initiate_recovery_with_existing c g (Some prev) signed_gen hq now k pq = None) /\
    (signed_gen <> guardian_gen c ->
     initiate_recovery_with_existing c g (Some prev) signed_gen hq now k pq = None).
Proof.
  intros c g prev signed_gen hq now k pq.
  split.
  - intro Hlive.
    unfold initiate_recovery_with_existing.
    rewrite Hlive.
    unfold initiate_recovery; simpl; reflexivity.
  - intro Hstale.
    unfold initiate_recovery_with_existing, initiate_recovery.
    assert (Hneq : N.eqb signed_gen (guardian_gen c) = false) by (apply N.eqb_neq; exact Hstale).
    rewrite Hneq, !andb_false_r, !andb_false_l; reflexivity.
Qed.
Print Assumptions expired_recovery_replaceable_only_with_fresh_guardian_gen.

Theorem scheme_5_permanently_banned_and_retiring_blocks_new_adoption :
  forall st sid,
    scheme_allows_existing_verify 5 st = false /\
    scheme_allows_new_adoption 5 st = false /\
    scheme_allows_new_adoption sid StatusRetiring = false /\
    (sid <> 5 -> scheme_allows_existing_verify sid StatusRetiring = true).
Proof.
  intros st sid.
  split; [|split; [|split]].
  - unfold scheme_allows_existing_verify, BANNED_SCHEME_FALCON_UNPADDED; simpl; reflexivity.
  - unfold scheme_allows_new_adoption, BANNED_SCHEME_FALCON_UNPADDED; simpl; reflexivity.
  - unfold scheme_allows_new_adoption; destruct (sid =? BANNED_SCHEME_FALCON_UNPADDED); reflexivity.
  - intro Hneq.
    unfold scheme_allows_existing_verify, BANNED_SCHEME_FALCON_UNPADDED.
    assert (H5 : (sid =? 5) = false) by (apply Nat.eqb_neq; exact Hneq).
    rewrite H5; simpl; reflexivity.
Qed.
Print Assumptions scheme_5_permanently_banned_and_retiring_blocks_new_adoption.

Theorem bootstrap_enforces_nonzero_id_and_triple_anticollision :
  forall aid ec er cd ik ipq isch ist c,
    bootstrap_account aid ec er cd ik ipq isch ist = Some c ->
    aid <> 0%N /\ ik <> 0%N /\
    ec = false /\ er = false /\ cd = false /\
    scheme_allows_new_adoption isch ist = true /\
    epoch c = 1%N.
Proof.
  intros aid ec er cd ik ipq isch ist c Hboot.
  unfold bootstrap_account in Hboot.
  destruct (negb (N.eqb aid 0%N) &&
            negb ec &&
            negb er &&
            negb cd &&
            negb (N.eqb ik 0%N) &&
            scheme_allows_new_adoption isch ist) eqn:Hcond; try discriminate.
  inversion Hboot; subst; clear Hboot; simpl.
  repeat rewrite andb_true_iff in Hcond.
  destruct Hcond as (((((Haid & Hec) & Her) & Hcd) & Hik) & Hsch).
  rewrite negb_true_iff, N.eqb_neq in Haid, Hik.
  rewrite negb_true_iff in Hec, Her, Hcd.
  repeat split; assumption || reflexivity.
Qed.
Print Assumptions bootstrap_enforces_nonzero_id_and_triple_anticollision.

Theorem rotate_custody_rejects_same_key_and_retiring_scheme :
  forall st pq sch status k,
    rotate_custody_checked st (custody_key (st_ctrl st)) pq sch status = None /\
    rotate_custody_checked st k pq sch StatusRetiring = None.
Proof.
  intros st pq sch status k.
  split.
  - unfold rotate_custody_checked.
    rewrite N.eqb_refl.
    destruct (N.eqb (custody_key (st_ctrl st)) 0%N); reflexivity.
  - unfold rotate_custody_checked, scheme_allows_new_adoption.
    destruct (negb (N.eqb k 0%N) && negb (N.eqb k (custody_key (st_ctrl st)))),
             (sch =? BANNED_SCHEME_FALCON_UNPADDED); reflexivity.
Qed.
Print Assumptions rotate_custody_rejects_same_key_and_retiring_scheme.

Theorem custody_or_guardian_mutation_purges_and_invalidates_pending_recovery :
  forall fst r new_k new_pq g_gen hq hc m gs fst_sg g_opt future_h,
    rec_epoch r = epoch (full_ctrl fst) ->
    rec_guard_gen r = guardian_gen (full_ctrl fst) ->
    set_guardians_full fst g_gen hq hc m gs = Some (fst_sg, g_opt) ->
    let fst_rot := rotate_custody_full fst new_k new_pq in
    full_recovery fst_rot = None /\
    full_recovery fst_sg = None /\
    finalize_recovery (full_ctrl fst_rot) r future_h = None /\
    finalize_recovery (full_ctrl fst_sg) r future_h = None.
Proof.
  intros fst r new_k new_pq g_gen hq hc m gs fst_sg g_opt future_h Hep Hgg Hsg fst_rot.
  unfold set_guardians_full in Hsg.
  destruct (set_guardians (full_ctrl fst) g_gen hq hc m gs) as [(c_sg, g_opt')|] eqn:Hset; try discriminate.
  inversion Hsg; subst; clear Hsg.
  pose proof (set_guardians_binds_and_advances_guardian_gen
                (full_ctrl fst) g_gen hq hc m gs c_sg g_opt false false 0 [] Hset) as (_ & Hnext_gg & _).
  split; [|split; [|split]].
  - unfold fst_rot, rotate_custody_full; simpl; reflexivity.
  - simpl; reflexivity.
  - unfold finalize_recovery, fst_rot, rotate_custody_full, rotate_custody; simpl.
    rewrite Hep.
    assert (Hneq : N.eqb (epoch (full_ctrl fst)) (N.succ (epoch (full_ctrl fst))) = false).
    { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (epoch (full_ctrl fst)) (eq_sym Heq)). }
    rewrite Hneq, !andb_false_r, !andb_false_l; reflexivity.
  - unfold finalize_recovery; simpl.
    rewrite Hgg, Hnext_gg.
    assert (Hneq : N.eqb (guardian_gen (full_ctrl fst)) (N.succ (guardian_gen (full_ctrl fst))) = false).
    { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (guardian_gen (full_ctrl fst)) (eq_sym Heq)). }
    rewrite Hneq, andb_false_r; reflexivity.
Qed.
Print Assumptions custody_or_guardian_mutation_purges_and_invalidates_pending_recovery.

Theorem live_check_witness_revokes_session_mid_tx_and_blocks_live_overwrite :
  forall c prev slot live_h caller sc vu ac mf,
    session_matches_current_gen c prev = true ->
    grant_session_slot c (SlotActive prev) (session_epoch c) sc vu ac mf = None /\
    check_witness_live c (revoke_single_session c slot) live_h caller = false /\
    check_witness_live (revoke_all_sessions c) (SlotActive prev) live_h caller = false.
Proof.
  intros c prev slot live_h caller sc vu ac mf Hmatch.
  split; [|split].
  - unfold grant_session_slot.
    rewrite Hmatch.
    unfold grant_session; simpl; reflexivity.
  - unfold check_witness_live, revoke_single_session; reflexivity.
  - unfold session_matches_current_gen in Hmatch.
    repeat rewrite andb_true_iff in Hmatch.
    destruct Hmatch as ((_ & _) & Hse).
    apply N.eqb_eq in Hse.
    unfold check_witness_live, session_matches_current_gen, revoke_all_sessions; simpl.
    rewrite Hse.
    assert (Hneq : N.eqb (session_epoch c) (N.succ (session_epoch c)) = false).
    { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (session_epoch c) (eq_sym Heq)). }
    rewrite Hneq, !andb_false_r, !andb_false_l; reflexivity.
Qed.
Print Assumptions live_check_witness_revokes_session_mid_tx_and_blocks_live_overwrite.

Theorem multi_witness_sequential_gas_bounded_by_max_verification_gas :
  forall c1 rest,
    multi_witness_within_gas_ceiling (c1 :: rest) = true ->
    (c1 <= MAX_VERIFICATION_GAS_DATOSHI)%N /\
    (sum_witness_gas rest <= MAX_VERIFICATION_GAS_DATOSHI - c1)%N.
Proof.
  intros c1 rest Hbound.
  unfold multi_witness_within_gas_ceiling in Hbound; simpl in Hbound.
  apply N.leb_le in Hbound.
  unfold MAX_VERIFICATION_GAS_DATOSHI in *; lia.
Qed.
Print Assumptions multi_witness_sequential_gas_bounded_by_max_verification_gas.

Theorem sound_witness_rules_enforce_session_boundary :
  forall req_caller target_h rules cur_h caller_h is_entry grp_h caller_grp_h,
    sound_session_rules req_caller target_h rules = true ->
    eval_witness_rules cur_h caller_h is_entry grp_h caller_grp_h rules = true ->
    (if req_caller then caller_h else cur_h) = target_h.
Proof.
  intros req_caller target_h rules cur_h caller_h is_entry grp_h caller_grp_h Hsound Heval.
  unfold sound_session_rules in Hsound.
  apply andb_true_iff in Hsound.
  destruct Hsound as (_ & Hall).
  assert (Hcond : forall wc,
    cond_enforces_boundary req_caller target_h wc = true ->
    eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h wc = true ->
    (if req_caller then caller_h else cur_h) = target_h).
  {
    intro wc; induction wc; simpl; intros Hcb Hce; try discriminate.
    - destruct req_caller; try discriminate.
      apply N.eqb_eq in Hcb; apply N.eqb_eq in Hce; congruence.
    - destruct req_caller; try discriminate.
      apply N.eqb_eq in Hcb; apply N.eqb_eq in Hce; congruence.
    - apply orb_true_iff in Hcb; apply andb_true_iff in Hce.
      destruct Hce as (Hl & Hr).
      destruct Hcb as [Hcb1 | Hcb2]; [exact (IHwc1 Hcb1 Hl) | exact (IHwc2 Hcb2 Hr)].
    - apply andb_true_iff in Hcb; apply orb_true_iff in Hce.
      destruct Hcb as (Hcb1 & Hcb2).
      destruct Hce as [Hl | Hr]; [exact (IHwc1 Hcb1 Hl) | exact (IHwc2 Hcb2 Hr)].
  }
  induction rules as [| rw rest IH]; simpl in *.
  - discriminate.
  - destruct (wr_action rw) eqn:Hact; simpl in Hall.
    + apply andb_true_iff in Hall; destruct Hall as (Hrw & Hrest).
      destruct (eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h (wr_cond rw)) eqn:Hm.
      * exact (Hcond (wr_cond rw) Hrw Hm).
      * exact (IH Hrest Heval).
    + destruct (eval_witness_cond cur_h caller_h is_entry grp_h caller_grp_h (wr_cond rw)); simpl in Heval.
      * discriminate.
      * exact (IH Hall Heval).
Qed.
Print Assumptions sound_witness_rules_enforce_session_boundary.

Theorem declarative_scheme_agility_lifecycle_sound :
  forall sid act_opt ha hr now,
    scheme_allows_existing_verify BANNED_SCHEME_FALCON_UNPADDED (resolve_declarative_scheme_status BANNED_SCHEME_FALCON_UNPADDED act_opt (Some hr) now) = false /\
    scheme_allows_new_adoption sid StatusRetiring = false /\
    (sid <> 0 -> sid <> BANNED_SCHEME_FALCON_UNPADDED ->
     (ha <= now)%N -> (hr <= now)%N ->
     let st := resolve_declarative_scheme_status sid (Some ha) (Some hr) now in
     st = StatusRetiring /\
     scheme_allows_existing_verify sid st = true /\
     scheme_allows_new_adoption sid st = false).
Proof.
  intros sid act_opt ha hr now.
  split; [|split].
  - unfold scheme_allows_existing_verify, BANNED_SCHEME_FALCON_UNPADDED; simpl; reflexivity.
  - unfold scheme_allows_new_adoption; destruct (sid =? BANNED_SCHEME_FALCON_UNPADDED); reflexivity.
  - intros Hnz Hnb Hha Hhr st.
    unfold st, resolve_declarative_scheme_status.
    assert (Hz : (sid =? 0) = false) by (apply Nat.eqb_neq; exact Hnz).
    assert (Hb : (sid =? BANNED_SCHEME_FALCON_UNPADDED) = false) by (apply Nat.eqb_neq; exact Hnb).
    rewrite Hz, Hb; simpl.
    apply N.leb_le in Hha; apply N.leb_le in Hhr.
    rewrite Hha, Hhr.
    split; [reflexivity|].
    split.
    + unfold scheme_allows_existing_verify; rewrite Hb; reflexivity.
    + unfold scheme_allows_new_adoption; rewrite Hb; reflexivity.
Qed.
Print Assumptions declarative_scheme_agility_lifecycle_sound.

Theorem tombstone_scoped_to_generation :
  forall c old_slot sc vu ac mf,
    let tb := revoke_single_session c old_slot in
    grant_session_slot c tb (session_epoch c) sc vu ac mf = None /\
    (ac <> smart_account_core_id ->
     (sc = SESSION_DIRECT \/ sc = SESSION_GUARD) ->
     exists s',
       grant_session_slot (revoke_all_sessions c) tb (N.succ (session_epoch c)) sc vu ac mf = Some (SlotActive s')).
Proof.
  intros c old_slot sc vu ac mf tb.
  split.
  - unfold tb, grant_session_slot, revoke_single_session.
    rewrite !N.eqb_refl; simpl.
    unfold grant_session; simpl; reflexivity.
  - intros Hac Hsc.
    unfold tb, grant_session_slot, revoke_single_session, revoke_all_sessions; simpl.
    assert (Hse_neq : N.eqb (session_epoch c) (N.succ (session_epoch c)) = false).
    { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (session_epoch c) (eq_sym Heq)). }
    rewrite Hse_neq, !andb_false_r; simpl.
    unfold grant_session; simpl.
    rewrite N.eqb_refl; simpl.
    assert (Hac_b : negb (N.eqb ac smart_account_core_id) = true) by (apply negb_true_iff, N.eqb_neq; exact Hac).
    rewrite Hac_b; simpl.
    destruct Hsc as [Hs | Hs]; subst sc; simpl;
      eexists; reflexivity.
Qed.
Print Assumptions tombstone_scoped_to_generation.

Theorem no_retired_key_witness_in_block_or_oracle :
  forall c new_k new_pq signed_ep signed_gen tag sig_ok slot live_h caller,
    (match tag with
     | TagBootstrap | TagBootstrapThreshold => signed_ep = 0%N /\ (1 <= epoch c)%N
     | _ => signed_ep = epoch c
     end) ->
    let c' := st_ctrl (rotate_custody (State c None) new_k new_pq) in
    check_witness_live_all c' tag signed_ep signed_gen sig_ok slot live_h caller = false.
Proof.
  intros c new_k new_pq signed_ep signed_gen tag sig_ok slot live_h caller Hbind c'.
  assert (Hneq_ep : N.eqb (epoch c) (N.succ (epoch c)) = false).
  { apply N.eqb_neq. intro Heq. exact (N.neq_succ_diag_l (epoch c) (eq_sym Heq)). }
  unfold c', check_witness_live_all, rotate_custody; simpl.
  destruct tag; simpl in *.
  - destruct (mode c); [rewrite Hbind, Hneq_ep; reflexivity | reflexivity].
  - destruct Hbind as (_ & Hge1).
    destruct (mode c); try reflexivity.
    assert (Hgt1 : N.eqb (N.succ (epoch c)) 1%N = false) by (apply N.eqb_neq; lia).
    rewrite Hgt1; reflexivity.
  - destruct (mode c); [reflexivity | rewrite Hbind, Hneq_ep; reflexivity].
  - rewrite Hbind, Hneq_ep; reflexivity.
  - destruct Hbind as (_ & Hge1).
    destruct (mode c); try reflexivity.
    assert (Hgt1 : N.eqb (N.succ (epoch c)) 1%N = false) by (apply N.eqb_neq; lia).
    rewrite Hgt1; reflexivity.
Qed.
Print Assumptions no_retired_key_witness_in_block_or_oracle.

Theorem witness_first_self_admin_sound :
  forall c is_entry is_oracle tag signed_ep signed_gen sig_ok slot live_h caller scope_ok,
    (authorize_admin_witness_first c false is_oracle tag signed_ep signed_gen sig_ok slot live_h caller scope_ok = false) /\
    (authorize_admin_witness_first c is_entry true tag signed_ep signed_gen sig_ok slot live_h caller scope_ok = false) /\
    (authorize_admin_witness_first c is_entry is_oracle TagSession signed_ep signed_gen sig_ok slot live_h caller scope_ok = false) /\
    (authorize_admin_witness_first c is_entry is_oracle tag signed_ep signed_gen sig_ok slot live_h caller scope_ok = true ->
     is_entry = true /\ is_oracle = false /\ scope_ok = true /\ tag <> TagSession /\
     check_witness_live_all c tag signed_ep signed_gen sig_ok slot live_h caller = true).
Proof.
  intros c is_entry is_oracle tag signed_ep signed_gen sig_ok slot live_h caller scope_ok.
  split; [|split; [|split]].
  - reflexivity.
  - unfold authorize_admin_witness_first; rewrite andb_false_r || simpl; destruct is_entry; reflexivity.
  - unfold authorize_admin_witness_first; destruct is_entry, is_oracle, scope_ok; simpl;
      rewrite ?andb_false_r; destruct (mode c); reflexivity.
  - intro H.
    unfold authorize_admin_witness_first in H.
    repeat rewrite andb_true_iff in H.
    destruct H as ((((Hentry & Hor) & Hsc) & Htag) & Hlive).
    apply negb_true_iff in Hor.
    assert (Hnot_sess : tag <> TagSession).
    { intro Heq; subst tag; destruct (mode c); discriminate. }
    repeat split; assumption.
Qed.
Print Assumptions witness_first_self_admin_sound.

Theorem apply_threshold_purges_pending_recovery :
  forall fst p now spendable fst' r_opt,
    apply_threshold_full fst p now spendable = Some (fst', r_opt) ->
    full_pending fst' = None /\ full_recovery fst' = None.
Proof.
  intros fst p now spendable fst' r_opt H.
  unfold apply_threshold_full in H.
  destruct (apply_threshold (full_ctrl fst) p now spendable) as [(c', ro)|]; try discriminate.
  inversion H; subst; simpl; split; reflexivity.
Qed.
Print Assumptions apply_threshold_purges_pending_recovery.

Theorem retiring_pq_scheme_breaks_future_pq_quorum :
  forall m xs,
    1 <= m ->
    m <= length xs ->
    forallb (fun p => match snd p with StatusRetiring => true | _ => false end) xs = true ->
    effective_pq_quorum_complete m xs = false.
Proof.
  intros m xs Hm Hlen Hret.
  unfold effective_pq_quorum_complete, effective_classic_count.
  assert (Hfilt : filter (fun p => negb (effective_pq_member (fst p) (snd p))) xs = xs).
  {
    clear Hm Hlen.
    induction xs as [| x rest IH]; simpl in *.
    - reflexivity.
    - apply andb_true_iff in Hret; destruct Hret as (Hx & Hrest).
      unfold effective_pq_member at 1.
      destruct (snd x); try discriminate; simpl.
      rewrite (IH Hrest). reflexivity.
  }
  rewrite Hfilt. apply Nat.ltb_ge. exact Hlen.
Qed.
Print Assumptions retiring_pq_scheme_breaks_future_pq_quorum.

Theorem wc_called_by_group_never_forges_contract_boundary :
  forall req_caller target_h g rules g_rules,
    rules = MkWitnessRule WrAllow (WcCalledByGroup g) :: g_rules ->
    sound_session_rules req_caller target_h rules = false.
Proof.
  intros req_caller target_h g rules g_rules Hrules.
  subst rules.
  unfold sound_session_rules; simpl.
  reflexivity.
Qed.
Print Assumptions wc_called_by_group_never_forges_contract_boundary.

Theorem policy_calibrated_timelock_3s_and_floor :
  forall base_blocks ms_per_block,
    effective_timelock_blocks THRESHOLD_DELAY_BLOCKS 3000%N = 201600%N /\
    effective_timelock_blocks THRESHOLD_DELAY_BLOCKS 15000%N = 40320%N /\
    N.le base_blocks (effective_timelock_blocks base_blocks ms_per_block).
Proof.
  intros base_blocks ms_per_block.
  split.
  - reflexivity.
  - split.
    + reflexivity.
    + unfold effective_timelock_blocks. apply N.le_max_l.
Qed.
Print Assumptions policy_calibrated_timelock_3s_and_floor.

Theorem get_recovery_exposes_guardian_gen_when_cleared :
  forall c m gs rec,
    get_recovery_view (Some c) None None = Some (0, guardian_gen c, [], None) /\
    get_recovery_view None None None = None /\
    get_recovery_view (Some c) (Some (GuardianRoster m gs)) rec = Some (m, guardian_gen c, gs, rec).
Proof.
  intros c m gs rec.
  repeat split; reflexivity.
Qed.
Print Assumptions get_recovery_exposes_guardian_gen_when_cleared.

Theorem proxy60_entry_iff :
  forall h_pq enabled explicit candidate parent,
    proxy60_entry_available h_pq enabled explicit candidate parent = true <->
    exists pq p, h_pq = Some pq /\ enabled = true /\ parent = Some p /\
      (pq <= (match explicit with Some sa => sa | None => pq end) <= candidate)%N /\
      N.succ p = candidate.
Proof.
  intros [pq|] [] explicit candidate [p|];
    cbn [proxy60_entry_available smartaccount_activation_height];
    try (split; [discriminate | intros (? & ? & ? & ? & ? & _); discriminate]).
  unfold layer0_pq_active.
  set (h := match explicit with Some sa => sa | None => pq end).
  split.
  - destruct (N.leb pq h) eqn:E; [|discriminate].
    rewrite andb_true_iff, N.leb_le, N.eqb_eq. apply N.leb_le in E.
    intros [Hnow Hparent]. exists pq, p. repeat split; assumption.
  - intros (q & r & Hq & _ & Hr & [Hfloor Hnow] & Hparent).
    injection Hq as <-. injection Hr as <-. fold h in Hfloor, Hnow.
    apply N.leb_le in Hfloor. rewrite Hfloor, andb_true_iff, N.leb_le, N.eqb_eq.
    split; assumption.
Qed.
Print Assumptions proxy60_entry_iff.

Theorem smartaccount_activation_unavailable :
  forall fork enabled explicit pq sa,
    smartaccount_activation_height None enabled explicit = None /\
    smartaccount_activation_height fork false explicit = None /\
    ((sa < pq)%N -> smartaccount_activation_height (Some pq) true (Some sa) = None).
Proof.
  intros [fork|] enabled explicit pq sa; repeat split;
    intro H; apply N.leb_gt in H; unfold smartaccount_activation_height, layer0_pq_active;
    rewrite H; reflexivity.
Qed.
Print Assumptions smartaccount_activation_unavailable.

Theorem proxy60_late_activation :
  forall pq sa candidate parent, (pq <= candidate < sa)%N ->
    layer0_pq_active pq candidate = true /\
    proxy60_entry_available (Some pq) true (Some sa) candidate parent = false.
Proof.
  intros pq sa candidate parent [Hpq Hsa]. split.
  - apply N.leb_le. exact Hpq.
  - destruct parent as [p|]; [|reflexivity].
    cbn [proxy60_entry_available smartaccount_activation_height]. unfold layer0_pq_active.
    rewrite (proj2 (N.leb_le pq sa) ltac:(lia)), (proj2 (N.leb_gt sa candidate) Hsa).
    reflexivity.
Qed.
Print Assumptions proxy60_late_activation.

Theorem proxy60_activation_boundaries :
  forall pq explicit h parent,
    smartaccount_activation_height (Some pq) true explicit = Some h ->
    (0 < h)%N ->
    proxy60_entry_available (Some pq) true explicit (N.pred h) parent = false /\
    proxy60_entry_available (Some pq) true explicit h None = false /\
    proxy60_entry_available (Some pq) true explicit h (Some (N.pred h)) = true /\
    proxy60_entry_available (Some pq) true explicit (N.succ h) (Some h) = true.
Proof.
  intros pq explicit h parent Hactive Hpos.
  unfold proxy60_entry_available. rewrite Hactive.
  destruct parent; cbn -[N.leb N.eqb N.succ N.pred];
    repeat split; try rewrite (proj2 (N.leb_gt h (N.pred h)) ltac:(lia));
    try reflexivity; rewrite andb_true_iff, N.leb_le, N.eqb_eq; lia.
Qed.
Print Assumptions proxy60_activation_boundaries.

Theorem proxy60_genesis_deployment :
  forall parent,
    proxy60_entry_available (Some 0%N) true None 1%N parent = true <->
    parent = Some 0%N.
Proof.
  intro parent. split.
  - rewrite proxy60_entry_iff. intros (pq & p & _ & _ & Hparent & _ & Hnext).
    replace p with 0%N in Hparent by lia. exact Hparent.
  - intros ->. reflexivity.
Qed.
Print Assumptions proxy60_genesis_deployment.

Theorem unified_key_identity_isolates_schemes :
  forall s1 s2 pk,
    s1 <> s2 ->
    unified_key_hash_eqb (SchemeKey s1 pk) (SchemeKey s2 pk) = false.
Proof.
  intros s1 s2 pk Hneq.
  unfold unified_key_hash_eqb; simpl.
  assert (H : (s1 =? s2) = false) by (apply Nat.eqb_neq; exact Hneq).
  rewrite H; reflexivity.
Qed.
Print Assumptions unified_key_identity_isolates_schemes.

Theorem threshold_genesis_starts_in_threshold_mode_and_rejects_single_key :
  forall aid ec er cd m xs active c r k e,
    bootstrap_threshold_account aid ec er cd m xs active = Some (c, r) ->
    aid <> 0%N /\
    ec = false /\ er = false /\ cd = false /\
    active = true /\
    valid_roster_dims m xs = true /\
    mode c = ModeThreshold /\
    epoch c = 1%N /\
    roster_gen c = 1%N /\
    threshold_m r = m /\
    members r = xs /\
    authorize_single c k e = false.
Proof.
  intros aid ec er cd m xs active c r k e Hboot.
  unfold bootstrap_threshold_account in Hboot.
  destruct (negb (N.eqb aid 0%N) && negb ec && negb er && negb cd && valid_roster_dims m xs && active) eqn:Hcond;
    try discriminate.
  repeat rewrite andb_true_iff in Hcond.
  destruct Hcond as (((((Haid & Hec) & Her) & Hcd) & Hdim) & Hact).
  rewrite negb_true_iff, N.eqb_neq in Haid.
  rewrite negb_true_iff in Hec, Her, Hcd.
  destruct xs as [| (fk, fpq) rest]; try discriminate.
  inversion Hboot; subst; clear Hboot; simpl.
  repeat split; try assumption || reflexivity.
Qed.
Print Assumptions threshold_genesis_starts_in_threshold_mode_and_rejects_single_key.

Theorem threshold_genesis_witness_first_admin_sound :
  forall c is_entry is_oracle signed_ep signed_gen sig_ok slot live_h caller scope_ok,
    (mode c = ModeSingleKey ->
     authorize_admin_witness_first c is_entry is_oracle TagBootstrapThreshold signed_ep signed_gen sig_ok slot live_h caller scope_ok = false) /\
    (authorize_admin_witness_first c is_entry is_oracle TagBootstrapThreshold signed_ep signed_gen sig_ok slot live_h caller scope_ok = true ->
     mode c = ModeThreshold /\ is_entry = true /\ is_oracle = false /\ scope_ok = true /\
     epoch c = 1%N /\ roster_gen c = 1%N /\ signed_ep = 0%N /\ signed_gen = 0%N).
Proof.
  intros c is_entry is_oracle signed_ep signed_gen sig_ok slot live_h caller scope_ok.
  split.
  - intro Hmode. unfold authorize_admin_witness_first. rewrite Hmode. rewrite !andb_false_r. reflexivity.
  - intro H. unfold authorize_admin_witness_first, check_witness_live_all in H.
    destruct (mode c) eqn:Hm; [rewrite !andb_false_r in H; discriminate|].
    repeat rewrite andb_true_iff in H.
    destruct H as ((((Hentry & Hor) & Hsc) & _) & ((((Hep & Hrg) & Hsep) & Hsgen) & _)).
    apply negb_true_iff in Hor.
    apply N.eqb_eq in Hep; apply N.eqb_eq in Hrg; apply N.eqb_eq in Hsep; apply N.eqb_eq in Hsgen.
    repeat split; assumption || reflexivity.
Qed.
Print Assumptions threshold_genesis_witness_first_admin_sound.

Theorem account_mode_roster_invariant_across_transitions :
  forall aid ec er cd ik ipq isch ist m xs active now spendable p rec,
    (forall c1,
       bootstrap_account aid ec er cd ik ipq isch ist = Some c1 ->
       valid_mode_roster_pair c1 None = true /\ (1 <= epoch c1)%N) /\
    (forall c2 r2,
       bootstrap_threshold_account aid ec er cd m xs active = Some (c2, r2) ->
       valid_mode_roster_pair c2 (Some r2) = true /\ (1 <= epoch c2)%N) /\
    (forall c0 c' r_opt',
       (1 <= epoch c0)%N ->
       apply_threshold c0 p now spendable = Some (c', r_opt') ->
       valid_mode_roster_pair c' r_opt' = true /\ (1 <= epoch c')%N) /\
    (forall c0 c',
       (1 <= epoch c0)%N ->
       finalize_recovery c0 rec now = Some c' ->
       valid_mode_roster_pair c' None = true /\ (1 <= epoch c')%N).
Proof.
  intros aid ec er cd ik ipq isch ist m xs active now spendable p rec.
  split; [| split; [| split]].
  - intros ca H.
    pose proof H as Horig.
    apply bootstrap_enforces_nonzero_id_and_triple_anticollision in H.
    destruct H as (_ & _ & _ & _ & _ & _ & Hep).
    split.
    + unfold valid_mode_roster_pair, bootstrap_account in *.
      destruct (negb (N.eqb aid 0%N) && negb ec && negb er && negb cd && negb (N.eqb ik 0%N) && scheme_allows_new_adoption isch ist);
        try discriminate.
      inversion Horig; subst; reflexivity.
    + lia.
  - intros ca ra H.
    apply (threshold_genesis_starts_in_threshold_mode_and_rejects_single_key aid ec er cd m xs active ca ra 0%N 0%N) in H.
    destruct H as (_ & _ & _ & _ & _ & Hdim & Hmode & Hep & _ & Htm & Hmem & _).
    split.
    + unfold valid_mode_roster_pair. rewrite Hmode, Htm, Hmem. exact Hdim.
    + lia.
  - intros c_in c_out r_opt_out Hep H.
    unfold apply_threshold in H.
    destruct (N.leb (prop_ready p) now && N.leb now (prop_end p) && N.eqb (prop_epoch p) (epoch c_in) && N.eqb (prop_gen p) (roster_gen c_in));
      try discriminate.
    destruct (prop_m p =? 0);
      [destruct (spendable && explicit_custody_target c_in (prop_members p)); try discriminate; inversion H; subst; split; [reflexivity | simpl; lia] |
       destruct (valid_roster_dims (prop_m p) (prop_members p)) eqn:Hd; try discriminate; inversion H; subst; split; [simpl; exact Hd | simpl; lia]].
  - intros c_in c_out Hep H.
    apply finalize_recovery_resets_mode_and_advances_epoch in H.
    destruct H as (_ & _ & Hmode & Hep' & _).
    split.
    + unfold valid_mode_roster_pair. rewrite Hmode. reflexivity.
    + lia.
Qed.
Print Assumptions account_mode_roster_invariant_across_transitions.
