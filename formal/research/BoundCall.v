(* Research only. Scope mode 3 (BoundCall): the one invocation script a session accepts and the call
   constraint it is derived from. Bytes are list N (every element below 256). Not part of the v1 proof
   counts; formal/test_bound_call_research.py checks it with coqc and coqchk, and formal/bound-call.test.mjs
   compares the same bytes with the shared builder in shared/nativeSmartAccount.mjs through
   tests/fixtures/bound-call-corpus.json. *)
From Coq Require Import Bool.Bool Lists.List Arith.PeanoNat NArith.NArith Lia.
Import ListNotations.
Local Open Scope N_scope.

(* ================================================================== little-endian integers *)
Fixpoint put_le (width : nat) (x : N) : list N :=
  match width with
  | O => []
  | S k => x mod 256 :: put_le k (x / 256)
  end.

Fixpoint get_le (bs : list N) : N :=
  match bs with
  | [] => 0
  | b :: rest => b + 256 * get_le rest
  end.

Definition fits (width : nat) (x : N) : Prop := x < 256 ^ N.of_nat width.

Lemma le_width :
  forall w x, length (put_le w x) = w.
Proof. induction w; intro x; cbn [put_le length]; [reflexivity | rewrite IHw; reflexivity]. Qed.
Print Assumptions le_width.

Lemma little_endian_roundtrip :
  forall width x, fits width x -> get_le (put_le width x) = x.
Proof.
  unfold fits. induction width as [|w IH]; intros x Bound.
  - cbn. unfold fits in Bound. rewrite N.pow_0_r in Bound. simpl in Bound. lia.
  - rewrite Nat2N.inj_succ, N.pow_succ_r in Bound by lia.
    cbn [put_le get_le]. rewrite IH by (apply N.Div0.div_lt_upper_bound; exact Bound).
    change (x mod 256 + 256 * (x / 256) = x). rewrite N.add_comm. symmetry. apply N.div_mod. discriminate.
Qed.
Print Assumptions little_endian_roundtrip.

Lemma le_split :
  forall bs, get_le bs < 256 ^ N.of_nat (length bs) \/ ~ Forall (fun b => b < 256) bs.
Proof.
  induction bs as [|b bs IH]; [left; cbn; lia|]. cbn [get_le length].
  destruct (N.ltb_spec b 256) as [Hb | Hb].
  - destruct IH as [H | H].
    + left. rewrite Nat2N.inj_succ, N.pow_succ_r by lia.
      assert (Hp : 256 * get_le bs < 256 * 256 ^ N.of_nat (length bs))
        by (apply N.mul_lt_mono_pos_l; [lia | exact H]).
      lia.
    + right. intro Hall. inversion Hall as [|? ? _ Hbs]; subst. contradiction.
  - right. intro Hall. inversion Hall as [|? ? Hb' _]; subst. lia.
Qed.
Print Assumptions le_split.

(* A byte string below 256 is the little-endian encoding of its own value. *)
Lemma put_le_get_le :
  forall b, Forall (fun x => x < 256) b -> put_le (length b) (get_le b) = b.
Proof.
  induction b as [|x b IH]; intros Hall; [reflexivity|].
  inversion Hall as [|? ? Hx Hb]; subst. cbn [get_le put_le length].
  replace (x + 256 * get_le b) with (x + get_le b * 256) by lia.
  rewrite N.Div0.mod_add by discriminate. rewrite N.mod_small by exact Hx.
  replace (x + get_le b * 256) with (get_le b * 256 + x) by lia.
  rewrite N.div_add_l by discriminate. rewrite N.div_small by lia.
  rewrite N.add_0_r, IH by exact Hb. reflexivity.
Qed.
Print Assumptions put_le_get_le.

(* ================================================================== minimal integer pushes *)
(* PUSHINT widths are 1, 2, 4, 8, 16 and 32 bytes; width k below is 2^k bytes. An integer below
   2^(8 * width - 1) is non-negative in its width; the encoder picks the first width that fits and the
   decoder refuses every value that would fit a shorter width, so one amount has one accepted push. *)
Definition width (k : nat) : nat :=
  match k with O => 1%nat | S O => 2%nat | S (S O) => 4%nat | S (S (S O)) => 8%nat | S (S (S (S O))) => 16%nat | _ => 32%nat end.
Definition width_bound (k : nat) : N :=
  match k with
  | 0%nat => 128
  | 1%nat => 32768
  | 2%nat => 2147483648
  | 3%nat => 9223372036854775808
  | 4%nat => 170141183460469231731687303715884105728
  | _ => 57896044618658097711785492504343953926634992332820282019728792003956564819968
  end.
(* Values below this fit the next shorter push (PUSH0..PUSH16 for width 1). *)
Definition half_bound (k : nat) : N :=
  match k with 0%nat => 17 | 1%nat => 128 | 2%nat => 32768 | 3%nat => 2147483648 | 4%nat => 9223372036854775808 | _ => 170141183460469231731687303715884105728 end.

Lemma half_is_previous_bound :
  forall (k : nat), (k <= 4)%nat -> half_bound (S k) = width_bound k.
Proof. intros k Hk; destruct k as [|[|[|[|[|k]]]]]; try reflexivity; exfalso; lia. Qed.
Print Assumptions half_is_previous_bound.

Lemma bound_below_power :
  forall (k : nat), width_bound k <= 256 ^ N.of_nat (width k).
Proof. destruct k as [|[|[|[|[|k]]]]]; cbn [width_bound width]; cbn; lia. Qed.
Print Assumptions bound_below_power.

Lemma bounds_increase :
  forall (j k : nat), (j <= k)%nat -> width_bound j <= width_bound k.
Proof.
  intros j k H. destruct j as [|[|[|[|[|j]]]]]; destruct k as [|[|[|[|[|k]]]]]; cbn [width_bound]; try lia.
  all: try reflexivity; exfalso; lia.
Qed.
Print Assumptions bounds_increase.

(* The first width (index k, k <= 4) whose bound exceeds x; PUSHINT256 otherwise. *)
Fixpoint push_int_chain (steps : nat) (k : nat) (x : N) : list N :=
  match steps with
  | O => 5 :: put_le (width 5) x
  | S steps' => if x <? width_bound k then N.of_nat k :: put_le (width k) x else push_int_chain steps' (S k) x
  end.

Definition push_int_from (k : nat) (x : N) : list N := push_int_chain ((5 - k)%nat) k x.
Definition push_int (x : N) : list N := if x <=? 16 then [16 + x] else push_int_from 0 x.
Definition two_pow_255 : N := width_bound 5.

(* Reads one integer push at the head of s; fails on any non-minimal or negative encoding. *)
Definition int_at (k : nat) (s : list N) : option (N * list N) :=
  let body := firstn (width k) s in
  if (length body <? width k)%nat then None
  else let u := get_le body in
    if negb (u <? width_bound k) then None else
    if u <? half_bound k then None else Some (u, skipn (width k) s).

Definition read_int (s : list N) : option (N * list N) :=
  match s with
  | [] => None
  | op :: rest =>
      if andb (16 <=? op) (op <=? 32) then Some (op - 16, rest)
      else if op <=? 5 then int_at (N.to_nat op) rest else None
  end.

Lemma half_bound_min :
  forall (k : nat), 17 <= half_bound k.
Proof. destruct k as [|[|[|[|[|k]]]]]; cbn [half_bound]; try lia; exact Hk. Qed.
Print Assumptions half_bound_min.

Lemma firstn_exact :
  forall (n : nat) (l rest : list N), length l = n -> firstn n (l ++ rest) = l.
Proof.
  intros n l rest H. rewrite firstn_app, H, Nat.sub_diag, firstn_O, app_nil_r.
  rewrite <- H at 1. apply firstn_all.
Qed.
Print Assumptions firstn_exact.

Lemma skipn_exact :
  forall (l rest : list N) (n : nat), length l = n -> skipn n (l ++ rest) = rest.
Proof.
  induction l as [|a l IH]; intros rest n H; subst n; cbn [skipn]; [reflexivity|apply IH; reflexivity].
Qed.
Print Assumptions skipn_exact.

Lemma int_at_push :
  forall k x rest, half_bound k <=? x = true -> x <? width_bound k = true ->
  int_at k (put_le (width k) x ++ rest) = Some (x, rest).
Proof.
  intros k x rest Hlow Hhigh. unfold int_at. cbv zeta.
  rewrite firstn_exact by apply le_width. rewrite skipn_exact by apply le_width.
  rewrite little_endian_roundtrip.
  - rewrite le_width, Nat.ltb_irrefl. rewrite Hhigh. cbn [negb].
    rewrite (proj2 (N.ltb_ge x (half_bound k))) by (apply N.leb_le; exact Hlow). reflexivity.
  - eapply N.lt_le_trans; [apply N.ltb_lt; exact Hhigh | apply bound_below_power].
Qed.
Print Assumptions int_at_push.


Lemma push_int_chain_step :
  forall steps k x, push_int_chain (S steps) k x =
    if x <? width_bound k then N.of_nat k :: put_le (width k) x else push_int_chain steps (S k) x.
Proof. reflexivity. Qed.
Print Assumptions push_int_chain_step.

Lemma push_int_from_step :
  forall (j : nat) x, (j <= 4)%nat -> width_bound j <=? x = true -> push_int_from j x = push_int_from (S j) x.
Proof.
  intros j x Hj Hx. apply N.leb_le in Hx. unfold push_int_from.
  replace (5 - j)%nat with (S (5 - S j))%nat by lia. cbn [push_int_chain].
  rewrite (proj2 (N.ltb_ge x (width_bound j))) by exact Hx. reflexivity.
Qed.
Print Assumptions push_int_from_step.

Lemma push_int_from_reach :
  forall (k i : nat) x, (i <= k)%nat -> (k <= 5)%nat -> width_bound (Nat.pred k) <=? x = true ->
  push_int_from i x = push_int_from k x.
Proof.
  induction k as [|k IH]; intros i x Hik Hk Hx.
  - assert (i = 0%nat) by lia. subst. reflexivity.
  - destruct (Nat.eq_dec i (S k)) as [-> | Hne]; [reflexivity|].
    apply N.leb_le in Hx.
    assert (Hx' : width_bound (Nat.pred k) <=? x = true).
    { destruct k as [|k']; cbn [Nat.pred] in Hx |- *.
      - apply N.leb_le. exact Hx.
      - apply N.leb_le.
        assert (Hinc : width_bound k' <= width_bound (S k')) by (apply bounds_increase; lia).
        eapply N.le_trans; [exact Hinc | exact Hx]. }
    assert (Hik' : (i <= k)%nat) by lia. assert (Hk' : (k <= 5)%nat) by lia.
    rewrite (IH i x Hik' Hk' Hx').
    apply push_int_from_step; [lia|]. apply N.leb_le. exact Hx.
Qed.
Print Assumptions push_int_from_reach.

Lemma push_int_from_at :
  forall (k : nat) x, (k <= 4)%nat -> half_bound k <=? x = true -> x <? width_bound k = true ->
  push_int_from 0 x = N.of_nat k :: put_le (width k) x.
Proof.
  intros k x Hk Hlow Hhigh. destruct k as [|k'].
  - unfold push_int_from. cbn [push_int_chain Nat.sub]. rewrite Hhigh. reflexivity.
  - cbn [Nat.pred] in *.
    rewrite half_is_previous_bound in Hlow by lia.
    rewrite push_int_from_reach with (i := 0%nat) (k := S k') by (try lia; exact Hlow).
    unfold push_int_from. replace (5 - S k')%nat with (S (5 - S (S k')))%nat by lia.
    cbn [push_int_chain]. rewrite Hhigh. reflexivity.
Qed.
Print Assumptions push_int_from_at.

Lemma push_int_from_wide :
  forall x, width_bound 4 <=? x = true -> push_int_from 0 x = 5 :: put_le (width 5) x.
Proof.
  intros x Hx. apply N.leb_le in Hx.
  rewrite push_int_from_reach with (k := 5%nat) by (try lia; cbn [Nat.pred]; apply N.leb_le; exact Hx).
  unfold push_int_from. replace (5 - 5)%nat with 0%nat by lia. cbn [push_int_chain].
  reflexivity.
Qed.
Print Assumptions push_int_from_wide.

(* The prefix of a byte string whose length is w and value is u is the little-endian encoding of u. *)
Lemma prefix_is_encoding :
  forall (w : nat) (s : list N) u rest, length (firstn w s) = w -> Forall (fun b => b < 256) s ->
  u = get_le (firstn w s) -> rest = skipn w s -> s = put_le w u ++ rest.
Proof.
  intros w s u rest Hlen Hall -> ->.
  assert (Hbody : Forall (fun b => b < 256) (firstn w s)).
  { apply Forall_forall. intros byte Hin. rewrite Forall_forall in Hall. apply Hall.
    rewrite <- (firstn_skipn w s). apply in_or_app. left. exact Hin. }
  rewrite <- (firstn_skipn w s) at 1.
  replace (put_le w (get_le (firstn w s))) with (put_le (length (firstn w s)) (get_le (firstn w s)))
    by (rewrite Hlen; reflexivity).
  rewrite (put_le_get_le _ Hbody). reflexivity.
Qed.
Print Assumptions prefix_is_encoding.

Lemma int_at_sound :
  forall (k : nat) s u rest, Forall (fun b => b < 256) s -> int_at k s = Some (u, rest) ->
  s = put_le (width k) u ++ rest /\ half_bound k <=? u = true /\ u <? width_bound k = true.
Proof.
  intros k s u rest Hbytes H. unfold int_at in H. cbv zeta in H.
  destruct (Nat.ltb_spec (length (firstn (width k) s)) (width k)) as [Hshort | Hlong]; [discriminate|].
  destruct (N.ltb_spec (get_le (firstn (width k) s)) (width_bound k)) as [Hb | Hb]; [|cbn in H; discriminate].
  destruct (N.ltb_spec (get_le (firstn (width k) s)) (half_bound k)) as [Hl | Hl]; [cbn in H; discriminate|].
  injection H as <- <-.
  assert (Hw : (width k <= length s)%nat).
  { pose proof (firstn_length (width k) s) as Hfl.
    pose proof (Nat.le_min_r (width k) (length s)) as Hm. lia. }
  assert (Hlen : length (firstn (width k) s) = width k)
    by (rewrite firstn_length, (Nat.min_l (width k) (length s) Hw); reflexivity).
  split; [| split].
  - apply (prefix_is_encoding (width k) s); [exact Hlen | exact Hbytes | reflexivity | reflexivity].
  - apply N.leb_le. exact Hl.
  - apply N.ltb_lt. exact Hb.
Qed.
Print Assumptions int_at_sound.

Lemma leb_true : forall a b, a <= b -> (a <=? b) = true.
Proof. intros a b H. apply N.leb_le. exact H. Qed.
Print Assumptions leb_true.

Lemma leb_false : forall a b, b < a -> (a <=? b) = false.
Proof. intros a b H. apply N.leb_gt. exact H. Qed.
Print Assumptions leb_false.

Lemma push_int_small : forall x, x <= 16 -> push_int x = [16 + x].
Proof. intros x H. unfold push_int. rewrite (leb_true x 16 H). reflexivity. Qed.
Print Assumptions push_int_small.

Lemma push_int_big : forall x, 16 < x -> push_int x = push_int_from 0 x.
Proof. intros x H. unfold push_int. rewrite (leb_false x 16 H). reflexivity. Qed.
Print Assumptions push_int_big.

(* A width index below 6 always reads through the width branch of read_int. *)
Lemma read_int_of_nat :
  forall (k : nat) x rest, (k <= 5)%nat ->
    read_int (N.of_nat k :: put_le (width k) x ++ rest) = int_at k (put_le (width k) x ++ rest).
Proof.
  intros k x rest Hk.
  destruct k as [|[|[|[|[|[|k]]]]]]; cbn [N.of_nat read_int andb N.leb N.to_nat];
    try reflexivity; exfalso; lia.
Qed.
Print Assumptions read_int_of_nat.

(* The canonical encoder is read back by the canonical reader, whatever width it picked. *)
Lemma chain_decodes :
  forall steps (k : nat) x rest,
    (k + steps)%nat = 5%nat -> half_bound k <=? x = true -> x <? two_pow_255 = true ->
    read_int (push_int_chain steps k x ++ rest) = Some (x, rest).
Proof.
  induction steps as [|steps IH]; intros k x rest Hks Hlow Hx.
  - assert (k = 5%nat) by lia. subst k.
    cbn [push_int_chain]. change 5 with (N.of_nat 5).
    cbn [app]. rewrite read_int_of_nat by lia.
    apply int_at_push; [exact Hlow | unfold two_pow_255 in Hx; exact Hx].
  - cbn [push_int_chain].
    destruct (N.ltb_spec x (width_bound k)) as [Hlt | Hge].
    + cbn [app]. rewrite read_int_of_nat by lia.
      apply int_at_push; [exact Hlow | apply N.ltb_lt; exact Hlt].
    + apply (IH (S k) x rest).
      * lia.
      * apply N.leb_le. rewrite (half_is_previous_bound k ltac:(lia)). exact Hge.
      * exact Hx.
Qed.
Print Assumptions chain_decodes.

Theorem push_int_decodes :
  forall x rest, x <? two_pow_255 = true -> read_int (push_int x ++ rest) = Some (x, rest).
Proof.
  intros x rest Hx.
  destruct (N.leb_spec x 16) as [Hle | Hgt].
  - rewrite (push_int_small x Hle). cbn [app]. cbn [read_int].
    rewrite (leb_true 16 (16 + x) ltac:(lia)), (leb_true (16 + x) 32 ltac:(lia)).
    cbn [andb]. replace (16 + x - 16) with x by lia. reflexivity.
  - rewrite (push_int_big x Hgt). unfold push_int_from.
    apply chain_decodes; [lia | apply N.leb_le; cbn [half_bound]; lia | exact Hx].
Qed.
Print Assumptions push_int_decodes.

(* A push the reader accepts is the canonical push of the value it read: no padding survives. *)
Theorem read_int_encodes :
  forall s n rest, Forall (fun b => b < 256) s -> read_int s = Some (n, rest) -> s = push_int n ++ rest.
Proof.
  intros [|op s] n rest Hbytes H; [cbn [read_int] in H; discriminate|].
  inversion Hbytes as [|? ? Hbop Hrest]; subst.
  cbn [read_int] in H.
  destruct (N.leb_spec 16 op) as [Hlo | Hlo].
  - destruct (N.leb_spec op 32) as [Hhi | Hhi].
    + cbn [andb] in H. injection H as Hn Hr. subst n rest.
      rewrite (push_int_small (op - 16) ltac:(lia)). cbn [app].
      replace (16 + (op - 16)) with op by lia. reflexivity.
    + cbn [andb] in H.
      destruct (N.leb_spec op 5) as [Hsmall | Hsmall].
      * lia.
      * cbv iota in H. discriminate.
  - cbn [andb] in H.
    destruct (N.leb_spec op 5) as [Hsmall | Hsmall].
    + cbv iota in H.
      destruct (int_at (N.to_nat op) s) as [[u r'] |] eqn:E.
      * try rewrite E in H. injection H as Hn Hr. subst n rest.
        apply int_at_sound in E as [Henc [Hlow Hhigh]]; [|exact Hrest].
        rewrite Henc.
        destruct (N.leb_spec u 16) as [Hle | Hgt].
        -- exfalso. apply N.leb_le in Hlow. pose proof (half_bound_min (N.to_nat op)) as Hmin. lia.
        -- rewrite (push_int_big u Hgt).
           destruct (Nat.eq_dec (N.to_nat op) 5) as [Hk5 | Hne].
           ++ rewrite (push_int_from_wide u
                ltac:(rewrite Hk5 in Hlow; cbn [half_bound width_bound] in Hlow; exact Hlow)).
              assert (op = 5).
              { transitivity (N.of_nat (N.to_nat op)).
                - symmetry. apply N2Nat.id.
                - rewrite Hk5. reflexivity. }
              subst op. cbn [app N.to_nat]. reflexivity.
           ++ rewrite (push_int_from_at (N.to_nat op) u ltac:(lia) Hlow Hhigh).
              cbn [app]. rewrite (N2Nat.id op). reflexivity.
      * try rewrite E in H. discriminate.
    + cbv iota in H. discriminate.
Qed.
Print Assumptions read_int_encodes.

(* ================================================================== byte-string equality *)
Fixpoint list_eqb (a b : list N) : bool :=
  match a, b with
  | [], [] => true
  | x :: xs, y :: ys => N.eqb x y && list_eqb xs ys
  | _, _ => false
  end.

Lemma list_eqb_eq : forall a b, list_eqb a b = true -> a = b.
Proof.
  induction a as [|x xs IH]; intros [|y ys] H; cbn [list_eqb] in H; try discriminate; [reflexivity|].
  apply andb_true_iff in H as [H1 H2]. apply N.eqb_eq in H1. f_equal; [exact H1 | apply IH; exact H2].
Qed.
Print Assumptions list_eqb_eq.

Lemma list_eqb_refl : forall a, list_eqb a a = true.
Proof.
  induction a as [|x xs IH]; [reflexivity|]. cbn [list_eqb]. rewrite N.eqb_refl, IH. reflexivity.
Qed.
Print Assumptions list_eqb_refl.

(* ================================================================== canonical data pushes *)
(* DataPushSize: PUSHDATA1 (0x0C) up to 255 bytes, PUSHDATA2 (0x0D) up to 65535, PUSHDATA4 (0x0E) above.
   TryTakeMinimalPush refuses a header that is not the shortest one for the length, and refuses a length
   above the maximum the caller allows. BoundCall only reads fields of at most MaxData = 64 bytes, so the
   PUSHDATA2/4 branches are unreachable for the maxima it uses; read_data_sound states that as max <= 255. *)
Definition push_data (d : list N) : list N :=
  if (length d <=? 255)%nat then 12 :: (N.of_nat (length d) :: d)
  else if (N.of_nat (length d) <=? 65535) then 13 :: (put_le 2 (N.of_nat (length d)) ++ d)
  else 14 :: (put_le 4 (N.of_nat (length d)) ++ d).

Definition read_data (max : nat) (s : list N) : option (list N * list N) :=
  match s with
  | [] => None
  | op :: rest =>
      if op =? 12 then
        match rest with
        | [] => None
        | len :: body =>
            let n := N.to_nat len in
            if ((n <=? 255)%nat && (n <=? max)%nat) && (length (firstn n body) =? n)%nat
            then Some (firstn n body, skipn n body) else None
        end
      else if op =? 13 then
        match rest with
        | a :: b :: body =>
            let raw := get_le [a; b] in
            let n := N.to_nat raw in
            if ((256 <=? raw) && (raw <=? 65535) && (n <=? max)%nat) && (length (firstn n body) =? n)%nat
            then Some (firstn n body, skipn n body) else None
        | _ => None
        end
      else if op =? 14 then
        match rest with
        | a :: b :: c :: e :: body =>
            let raw := get_le [a; b; c; e] in
            let n := N.to_nat raw in
            if ((raw <? 2147483648) && (65536 <=? raw)) && ((n <=? max)%nat && (length (firstn n body) =? n)%nat)
            then Some (firstn n body, skipn n body) else None
        | _ => None
        end
      else None
  end.

Lemma read_data_sound :
  forall max s d rest, (max <= 255)%nat -> Forall (fun b => b < 256) s ->
    read_data max s = Some (d, rest) ->
    s = push_data d ++ rest /\ (length d <= max)%nat.
Proof.
  intros max s d rest Hmax Hbytes H.
  destruct s as [|op r0]; [discriminate|].
  inversion Hbytes as [|? ? Hop Hr0]; subst.
  cbn [read_data] in H.
  destruct (N.eqb_spec op 12) as [H12 | H12]; [|destruct (N.eqb_spec op 13) as [H13 | H13];
    [|destruct (N.eqb_spec op 14) as [H14 | H14]]].
  - subst op. destruct r0 as [|len body]; [discriminate|].
    cbn [read_data] in H.
    destruct (((N.to_nat len <=? 255)%nat && (N.to_nat len <=? max)%nat)
              && (length (firstn (N.to_nat len) body) =? N.to_nat len)%nat) eqn:HG;
      try rewrite HG in H; cbv iota in H; [|discriminate].
    apply andb_true_iff in HG as [HG1 Hlen].
    apply andb_true_iff in HG1 as [H255 Hmx].
    injection H as Hd Hr. subst d rest.
    split.
    + unfold push_data.
      assert (Hfl : length (firstn (N.to_nat len) body) = N.to_nat len)
        by (apply Nat.eqb_eq; exact Hlen).
      rewrite Hfl, H255. cbv iota. rewrite N2Nat.id. cbn [app].
      rewrite (firstn_skipn (N.to_nat len) body). reflexivity.
    + apply Nat.eqb_eq in Hlen. apply Nat.leb_le in Hmx. lia.
  - subst op. destruct r0 as [|a [|b body]]; try discriminate.
    cbn [read_data] in H.
    destruct (((256 <=? get_le [a; b]) && (get_le [a; b] <=? 65535) && (N.to_nat (get_le [a; b]) <=? max)%nat)
              && (length (firstn (N.to_nat (get_le [a; b])) body) =? N.to_nat (get_le [a; b]))%nat) eqn:HG;
      try rewrite HG in H; cbv iota in H; [|discriminate].
    apply andb_true_iff in HG as [HG1 _]. apply andb_true_iff in HG1 as [HG2 Hmx].
    apply andb_true_iff in HG2 as [Hlo _].
    exfalso. apply N.leb_le in Hlo. apply Nat.leb_le in Hmx. lia.
  - subst op. destruct r0 as [|a [|b [|c [|e body]]]]; try discriminate.
    cbn [read_data] in H.
    destruct (((get_le [a; b; c; e] <? 2147483648) && (65536 <=? get_le [a; b; c; e]))
              && ((N.to_nat (get_le [a; b; c; e]) <=? max)%nat
                  && (length (firstn (N.to_nat (get_le [a; b; c; e])) body) =? N.to_nat (get_le [a; b; c; e]))%nat)) eqn:HG;
      try rewrite HG in H; cbv iota in H; [|discriminate].
    apply andb_true_iff in HG as [HG1 HG2].
    apply andb_true_iff in HG1 as [_ Hlo]. apply andb_true_iff in HG2 as [Hmx _].
    exfalso. apply N.leb_le in Hlo. apply Nat.leb_le in Hmx. lia.
  - cbv iota in H. discriminate.
Qed.
Print Assumptions read_data_sound.

Lemma read_data_push :
  forall max d rest, (max <= 255)%nat -> (length d <= max)%nat ->
    read_data max (push_data d ++ rest) = Some (d, rest).
Proof.
  intros max d rest Hmax Hlen. unfold push_data.
  destruct (length d <=? 255)%nat eqn:H255.
  - cbn [app]. cbn [read_data]. rewrite N.eqb_refl. cbv iota. rewrite Nat2N.id.
    assert (Hmx : (length d <=? max)%nat = true) by (apply Nat.leb_le; exact Hlen).
    rewrite H255, Hmx.
    rewrite (firstn_exact (length d) d rest eq_refl).
    rewrite (skipn_exact d rest (length d) eq_refl).
    rewrite Nat.eqb_refl.
    cbn [andb]. reflexivity.
  - apply Nat.leb_gt in H255. lia.
Qed.
Print Assumptions read_data_push.

(* ================================================================== call constraints *)
(* TryParseCallConstraint: U8(kind) || U8(methodLength) || method || terms, and the terms must consume
   the rest of the record exactly, so one constraint has one encoding. *)
Definition MaxMethod : nat := 32.
Definition MaxData : nat := 64.

Definition is_ascii_letter (b : N) : bool :=
  ((65 <=? b) && (b <=? 90)) || ((97 <=? b) && (b <=? 122)).
Definition is_ascii_letter_or_digit (b : N) : bool :=
  is_ascii_letter b || ((48 <=? b) && (b <=? 57)).
Definition public_method (name : list N) : bool :=
  match name with
  | [] => false
  | c :: rest =>
      if (length name <=? MaxMethod)%nat && is_ascii_letter c
      then forallb is_ascii_letter_or_digit rest else false
  end.

Definition transfer_name : list N := [116; 114; 97; 110; 115; 102; 101; 114].

Inductive constraint : Type :=
| CFixedData (method : list N) (data : list N)
| CAmountCap (method : list N) (cap : N)
| CTransferCap (method : list N) (cap : N) (recipient : list N).

Definition method_of (c : constraint) : list N :=
  match c with CFixedData m _ => m | CAmountCap m _ => m | CTransferCap m _ _ => m end.

Definition put_be (w : nat) (x : N) : list N := rev (put_le w x).
Definition get_be (bs : list N) : N := get_le (rev bs).

Lemma get_be_put_be : forall w x, fits w x -> get_be (put_be w x) = x.
Proof. intros w x H. unfold get_be, put_be. rewrite rev_involutive. apply little_endian_roundtrip. exact H. Qed.
Print Assumptions get_be_put_be.

Lemma put_be_length : forall w x, length (put_be w x) = w.
Proof. intros w x. unfold put_be. rewrite rev_length, le_width. reflexivity. Qed.
Print Assumptions put_be_length.

Definition encode_constraint (c : constraint) : list N :=
  match c with
  | CFixedData m d => [1; N.of_nat (length m)] ++ m ++ [N.of_nat (length d)] ++ d
  | CAmountCap m cap => [2; N.of_nat (length m)] ++ m ++ put_be 8 cap
  | CTransferCap m cap r => [3; N.of_nat (length m)] ++ m ++ put_be 8 cap ++ r
  end.

Definition parse_constraint (bs : list N) : option constraint :=
  match bs with
  | kind :: mlen :: rest =>
      let ml := N.to_nat mlen in
      if ((1 <=? ml)%nat && (ml <=? MaxMethod)%nat && (ml <=? length rest)%nat) && public_method (firstn ml rest) then
        let method := firstn ml rest in
        let terms := skipn ml rest in
        if kind =? 1 then
          match terms with
          | [] => None
          | dlen :: d =>
              let dl := N.to_nat dlen in
              if (dl <=? MaxData)%nat && (length d =? dl)%nat
              then Some (CFixedData method d) else None
          end
        else if kind =? 2 then
          if (length terms =? 8)%nat then
            let cap := get_be terms in
            if cap =? 0 then None else Some (CAmountCap method cap)
          else None
        else if kind =? 3 then
          if (length terms =? 28)%nat && list_eqb method transfer_name then
            let cap := get_be (firstn 8 terms) in
            let r := skipn 8 terms in
            if (cap =? 0) || list_eqb r (repeat 0 20) then None else Some (CTransferCap method cap r)
          else None
        else None
      else None
  | _ => None
  end.

Lemma Forall_firstn : forall (P : N -> Prop) (n : nat) (l : list N), Forall P l -> Forall P (firstn n l).
Proof.
  intros P n l H. apply Forall_forall. intros b Hb. rewrite Forall_forall in H. apply H.
  rewrite <- (firstn_skipn n l). apply in_or_app. left. exact Hb.
Qed.
Print Assumptions Forall_firstn.

Lemma Forall_skipn : forall (P : N -> Prop) (n : nat) (l : list N), Forall P l -> Forall P (skipn n l).
Proof.
  intros P n l H. apply Forall_forall. intros b Hb. rewrite Forall_forall in H. apply H.
  rewrite <- (firstn_skipn n l). apply in_or_app. right. exact Hb.
Qed.
Print Assumptions Forall_skipn.

Lemma put_be_get_be_length :
  forall (l : list N), Forall (fun b => b < 256) l -> l = put_be (length l) (get_be l).
Proof.
  intros l Hall. unfold put_be, get_be. rewrite <- rev_length.
  assert (Hrev : Forall (fun b => b < 256) (rev l)).
  { apply Forall_forall. intros b Hb. rewrite Forall_forall in Hall. apply Hall. apply in_rev. exact Hb. }
  rewrite (put_le_get_le (rev l) Hrev). symmetry. apply rev_involutive.
Qed.
Print Assumptions put_be_get_be_length.

Theorem parse_constraint_canonical :
  forall bs c, Forall (fun b => b < 256) bs -> parse_constraint bs = Some c -> bs = encode_constraint c.
Proof.
  intros bs c Hbytes H.
  destruct bs as [|kind [|mlen rest]]; cbn [parse_constraint] in H; try discriminate.
  inversion Hbytes as [|? ? Hop Hr1]; subst.
  inversion Hr1 as [|? ? Hmlen Hrest]; subst.
  destruct (((1 <=? N.to_nat mlen)%nat && (N.to_nat mlen <=? MaxMethod)%nat && (N.to_nat mlen <=? length rest)%nat)
            && public_method (firstn (N.to_nat mlen) rest)) eqn:HG;
    try rewrite HG in H; cbv beta iota zeta in H; [|discriminate].
  apply andb_true_iff in HG as [HG1 Hpm].
  apply andb_true_iff in HG1 as [HG2 Hml].
  apply andb_true_iff in HG2 as [Hml1 Hml2].
  apply Nat.leb_le in Hml.
  assert (Hfl : length (firstn (N.to_nat mlen) rest) = N.to_nat mlen)
    by (rewrite firstn_length, (Nat.min_l (N.to_nat mlen) (length rest) Hml); reflexivity).
  destruct (N.eqb_spec kind 1) as [Hk1 | Hk1].
  - subst kind. try rewrite N.eqb_refl in H. cbv beta iota zeta in H.
    destruct (skipn (N.to_nat mlen) rest) as [|dlen d] eqn:Hterms;
      try rewrite Hterms in H; cbv beta iota zeta in H; [discriminate|].
    destruct (((N.to_nat dlen <=? MaxData)%nat) && (length d =? N.to_nat dlen)%nat) eqn:Hd;
      try rewrite Hd in H; cbv beta iota zeta in H; [|discriminate].
    injection H as Hc. subst c.
    apply andb_true_iff in Hd as [Hdl Hlen]. apply Nat.eqb_eq in Hlen.
    rewrite <- (firstn_skipn (N.to_nat mlen) rest) at 1. rewrite Hterms.
    cbn [encode_constraint].
    rewrite Hfl, Hlen, !N2Nat.id.
    cbn [app]. reflexivity.
  - destruct (N.eqb_spec kind 2) as [Hk2 | Hk2].
    + subst kind. try rewrite N.eqb_refl in H. cbv beta iota zeta in H.
      destruct (length (skipn (N.to_nat mlen) rest) =? 8)%nat eqn:Ht8;
        try rewrite Ht8 in H; cbv beta iota zeta in H; [|discriminate].
      destruct (get_be (skipn (N.to_nat mlen) rest) =? 0) eqn:Hcap;
        try rewrite Hcap in H; cbv beta iota zeta in H; [discriminate|].
      injection H as Hc. subst c.
      rewrite <- (firstn_skipn (N.to_nat mlen) rest) at 1.
      cbn [encode_constraint].
      assert (Hterms : skipn (N.to_nat mlen) rest = put_be 8 (get_be (skipn (N.to_nat mlen) rest))).
      { pose proof (put_be_get_be_length (skipn (N.to_nat mlen) rest)
                     (Forall_skipn _ (N.to_nat mlen) rest Hrest)) as Hpb.
        apply Nat.eqb_eq in Ht8. rewrite Ht8 in Hpb. exact Hpb. }
      rewrite Hterms at 1. rewrite Hfl, !N2Nat.id. cbn [app]. reflexivity.
    + destruct (N.eqb_spec kind 3) as [Hk3 | Hk3];
        [|try rewrite (proj2 (N.eqb_neq kind 3) Hk3) in H; cbv beta iota zeta in H; discriminate].
      subst kind. try rewrite N.eqb_refl in H. cbv beta iota zeta in H.
      destruct ((length (skipn (N.to_nat mlen) rest) =? 28)%nat
                && list_eqb (firstn (N.to_nat mlen) rest) transfer_name) eqn:Ht;
        try rewrite Ht in H; cbv beta iota zeta in H; [|discriminate].
      destruct ((get_be (firstn 8 (skipn (N.to_nat mlen) rest)) =? 0)
                || list_eqb (skipn 8 (skipn (N.to_nat mlen) rest)) (repeat 0 20)) eqn:Hr;
        try rewrite Hr in H; cbv beta iota zeta in H; [discriminate|].
      injection H as Hc. subst c.
      apply andb_true_iff in Ht as [Ht28 Htname]. apply Nat.eqb_eq in Ht28.
      apply list_eqb_eq in Htname.
      rewrite <- (firstn_skipn (N.to_nat mlen) rest) at 1.
      cbn [encode_constraint]. rewrite Hfl, Htname, !N2Nat.id.
      assert (Hterms : skipn (N.to_nat mlen) rest
                      = put_be 8%nat (get_be (firstn 8%nat (skipn (N.to_nat mlen) rest)))
                        ++ skipn 8%nat (skipn (N.to_nat mlen) rest)).
      { pose proof (put_be_get_be_length (firstn 8%nat (skipn (N.to_nat mlen) rest))
                     (Forall_firstn _ 8%nat _ (Forall_skipn _ (N.to_nat mlen) rest Hrest))) as Hpb.
        assert (H8 : length (firstn 8%nat (skipn (N.to_nat mlen) rest)) = 8%nat).
        { rewrite firstn_length, (Nat.min_l 8%nat (length (skipn (N.to_nat mlen) rest)) ltac:(lia)). reflexivity. }
        rewrite H8 in Hpb.
        transitivity (firstn 8%nat (skipn (N.to_nat mlen) rest) ++ skipn 8%nat (skipn (N.to_nat mlen) rest)).
        - symmetry. apply firstn_skipn.
        - rewrite Hpb at 1. reflexivity. }
      rewrite Hterms at 1. cbn [app]. try rewrite <- app_assoc. reflexivity.
Qed.
Print Assumptions parse_constraint_canonical.

(* ================================================================== the matcher *)
(* MatchesCallConstraint: the transaction script is the only input. PACK takes the stack top as the first
   argument, so arguments are pushed in reverse call order and every push is minimal. *)
Definition small (l : list N) : Prop := (length l <= 255)%nat.

Definition tail_bytes : list N := [65; 98; 125; 91; 82; 57].

Definition take_data (s : list N) (expected : list N) : option (list N) :=
  match read_data (length expected) s with
  | Some (d, rest) => if list_eqb d expected then Some rest else None
  | None => None
  end.

Definition take_amount (s : list N) (cap : N) : option (N * list N) :=
  match read_int s with
  | Some (n, rest) => if (0 <? n) && (n <=? cap) then Some (n, rest) else None
  | None => None
  end.

Definition take_count (s : list N) (args : nat) : option (list N) :=
  match s with
  | count :: op1 :: op2 :: rest =>
      if (count =? N.of_nat (16 + args)%nat) && (op1 =? 192) && (op2 =? 31) then Some rest else None
  | _ => None
  end.

Definition take_target (s : list N) (target : list N) : option (list N) :=
  match read_data 20 s with
  | Some (d, rest) =>
      if list_eqb d target && negb (list_eqb target (repeat 0 20)) && list_eqb rest tail_bytes
      then Some [] else None
  | None => None
  end.

Lemma Forall_app_r : forall (P : N -> Prop) (a b : list N), Forall P (a ++ b) -> Forall P b.
Proof.
  intros P a b H. apply Forall_forall. intros x Hx. rewrite Forall_forall in H. apply H. apply in_or_app. right. exact Hx.
Qed.
Print Assumptions Forall_app_r.

Lemma take_data_sound :
  forall s e rest, Forall (fun b => b < 256) s -> small e ->
    take_data s e = Some rest -> s = push_data e ++ rest.
Proof.
  intros s e rest Hbytes Hsmall H. unfold take_data in H.
  destruct (read_data (length e) s) as [[d r] |] eqn:E; [|discriminate].
  destruct (list_eqb d e) eqn:Heq; [|discriminate].
  injection H as Hr. subst rest.
  apply list_eqb_eq in Heq. subst d.
  destruct (read_data_sound (length e) s e r Hsmall Hbytes E) as [Henc _]. exact Henc.
Qed.
Print Assumptions take_data_sound.

Lemma take_amount_sound :
  forall s cap n rest, Forall (fun b => b < 256) s ->
    take_amount s cap = Some (n, rest) -> s = push_int n ++ rest /\ 0 < n /\ n <= cap.
Proof.
  intros s cap n rest Hbytes H. unfold take_amount in H.
  destruct (read_int s) as [[u r] |] eqn:E; [|discriminate].
  destruct ((0 <? u) && (u <=? cap)) eqn:Hb; [|discriminate].
  injection H as Hn Hr. subst n rest.
  apply andb_true_iff in Hb as [Hpos Hcap]. apply N.ltb_lt in Hpos. apply N.leb_le in Hcap.
  split; [apply read_int_encodes; [exact Hbytes | exact E] | split; assumption].
Qed.
Print Assumptions take_amount_sound.

Lemma take_count_sound :
  forall s args rest, take_count s args = Some rest -> s = [N.of_nat (16 + args)%nat; 192; 31] ++ rest.
Proof.
  intros s args rest H. unfold take_count in H.
  destruct s as [|count [|op1 [|op2 rest0]]]; try discriminate.
  destruct ((count =? N.of_nat (16 + args)%nat) && (op1 =? 192) && (op2 =? 31)) eqn:Hb; [|discriminate].
  injection H as <-.
  apply andb_true_iff in Hb as [Hb1 Hop2]. apply andb_true_iff in Hb1 as [Hcount Hop1].
  apply N.eqb_eq in Hcount. apply N.eqb_eq in Hop1. apply N.eqb_eq in Hop2.
  subst count op1 op2. reflexivity.
Qed.
Print Assumptions take_count_sound.

Lemma take_target_sound :
  forall s t rest, Forall (fun b => b < 256) s ->
    take_target s t = Some rest -> s = push_data t ++ tail_bytes /\ rest = [].
Proof.
  intros s t rest Hbytes H. unfold take_target in H.
  destruct (read_data 20 s) as [[d r] |] eqn:E; [|discriminate].
  destruct (list_eqb d t && negb (list_eqb t (repeat 0 20)) && list_eqb r tail_bytes) eqn:Hb; [|discriminate].
  injection H as <-.
  apply andb_true_iff in Hb as [Hb1 Hr]. apply andb_true_iff in Hb1 as [Hdt _].
  apply list_eqb_eq in Hdt. subst d. apply list_eqb_eq in Hr. subst r.
  destruct (read_data_sound 20 s t tail_bytes ltac:(lia) Hbytes E) as [Henc _].
  split; [exact Henc | reflexivity].
Qed.
Print Assumptions take_target_sound.

Record call : Type := mkCall {
  call_proxy : list N;
  call_recipient : list N;
  call_amount : N;
  call_data : list N;
  call_method : list N;
  call_target : list N;
  call_arguments : nat
}.

Definition fixed_args (d : list N) : nat := (if (length d =? 0)%nat then 1 else 2)%nat.

Definition recognize (c : constraint) (proxy target : list N) (targs : nat) (s : list N) : option call :=
  match c with
  | CFixedData m d =>
      match (if (length d =? 0)%nat then Some s else take_data s d) with
      | Some s1 => match take_data s1 proxy with
        | Some s2 => match take_count s2 (fixed_args d) with
          | Some s3 => match take_data s3 m with
            | Some s4 => match take_target s4 target with
              | Some _ => Some (mkCall proxy [] 0 d m target (fixed_args d))
              | None => None end
            | None => None end
          | None => None end
        | None => None end
      | None => None end
  | CAmountCap m cap =>
      match take_amount s cap with
      | Some (amount, s1) => match take_data s1 proxy with
        | Some s2 => match take_count s2 2 with
          | Some s3 => match take_data s3 m with
            | Some s4 => match take_target s4 target with
              | Some _ => Some (mkCall proxy [] amount [] m target 2)
              | None => None end
            | None => None end
          | None => None end
        | None => None end
      | None => None end
  | CTransferCap m cap r =>
      match (if (targs =? 4)%nat
             then match s with
                  | [] => None
                  | op :: s0 => if op =? 16 then Some s0 else None
                  end
             else Some s) with
      | Some s0 => match take_amount s0 cap with
        | Some (amount, s1) => match take_data s1 r with
          | Some s2 => match take_data s2 proxy with
            | Some s3 => match take_count s3 targs with
              | Some s4 => match take_data s4 m with
                | Some s5 => match take_target s5 target with
                  | Some _ => Some (mkCall proxy r amount [] m target targs)
                  | None => None end
                | None => None end
              | None => None end
            | None => None end
          | None => None end
        | None => None end
      | None => None end
  end.

Definition script_of (c : constraint) (proxy target : list N) (targs : nat) (k : call) : list N :=
  match c with
  | CFixedData m d =>
      (if (length d =? 0)%nat then [] else push_data d)
      ++ push_data proxy ++ [N.of_nat (16 + fixed_args d)%nat; 192; 31]
      ++ push_data m ++ push_data target ++ tail_bytes
  | CAmountCap m cap =>
      push_int (call_amount k) ++ push_data proxy ++ [N.of_nat 18; 192; 31]
      ++ push_data m ++ push_data target ++ tail_bytes
  | CTransferCap m cap r =>
      (if (targs =? 4)%nat then [16] else [])
      ++ push_int (call_amount k) ++ push_data r ++ push_data proxy
      ++ [N.of_nat (16 + targs)%nat; 192; 31]
      ++ push_data m ++ push_data target ++ tail_bytes
  end.

(* A script the matcher accepts is exactly the template of the call it read: nothing before the first
   argument, nothing between the fields, no padding, no other opcode. *)
Theorem recognize_sound :
  forall c proxy target targs s k,
    Forall (fun b => b < 256) s ->
    small proxy -> small (method_of c) ->
    (match c with CFixedData _ d => small d | CTransferCap _ _ r => small r | CAmountCap _ _ => True end) ->
    recognize c proxy target targs s = Some k ->
    s = script_of c proxy target targs k.
Proof.
  intros c proxy target targs s k Hbytes Hproxy Hm Hkind H.
  destruct c as [m d | m cap | m cap r]; cbn [recognize] in H.
  - assert (Hd : small d) by (cbn in Hkind; exact Hkind).
    assert (Hm' : small m) by (cbn in Hm; exact Hm).
    destruct (length d =? 0)%nat eqn:Hd0; cbv beta iota zeta in H.
    + destruct (take_data s proxy) as [s2|] eqn:E2; [|discriminate].
      destruct (take_count s2 (fixed_args d)) as [s3|] eqn:E3; [|discriminate].
      destruct (take_data s3 m) as [s4|] eqn:E4; [|discriminate].
      destruct (take_target s4 target) as [s6|] eqn:E5; [|discriminate].
      injection H as Hk. rewrite <- Hk.
      pose proof (take_data_sound s proxy s2 Hbytes Hproxy E2) as H2.
      rewrite H2 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_count_sound s2 (fixed_args d) s3 E3) as H3.
      rewrite H3 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_data_sound s3 m s4 Hbytes Hm' E4) as H4.
      rewrite H4 in Hbytes. apply Forall_app_r in Hbytes.
      destruct (take_target_sound s4 target s6 Hbytes E5) as [H5 _].
      rewrite H2, H3, H4, H5. cbn [script_of]. rewrite Hd0.
      cbn [app]. rewrite !app_assoc. reflexivity.
    + destruct (take_data s d) as [s1|] eqn:E1; [|discriminate].
      destruct (take_data s1 proxy) as [s2|] eqn:E2; [|discriminate].
      destruct (take_count s2 (fixed_args d)) as [s3|] eqn:E3; [|discriminate].
      destruct (take_data s3 m) as [s4|] eqn:E4; [|discriminate].
      destruct (take_target s4 target) as [s6|] eqn:E5; [|discriminate].
      injection H as Hk. rewrite <- Hk.
      pose proof (take_data_sound s d s1 Hbytes Hd E1) as H1.
      rewrite H1 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_data_sound s1 proxy s2 Hbytes Hproxy E2) as H2.
      rewrite H2 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_count_sound s2 (fixed_args d) s3 E3) as H3.
      rewrite H3 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_data_sound s3 m s4 Hbytes Hm' E4) as H4.
      rewrite H4 in Hbytes. apply Forall_app_r in Hbytes.
      destruct (take_target_sound s4 target s6 Hbytes E5) as [H5 _].
      rewrite H1, H2, H3, H4, H5. cbn [script_of]. rewrite Hd0.
      cbn [app]. rewrite !app_assoc. reflexivity.
  - assert (Hm' : small m) by (cbn in Hm; exact Hm).
    destruct (take_amount s cap) as [[amount s1]|] eqn:E1; [|discriminate].
    destruct (take_data s1 proxy) as [s2|] eqn:E2; [|discriminate].
    destruct (take_count s2 2) as [s3|] eqn:E3; [|discriminate].
    destruct (take_data s3 m) as [s4|] eqn:E4; [|discriminate].
    destruct (take_target s4 target) as [s6|] eqn:E5; [|discriminate].
    injection H as <-.
    destruct (take_amount_sound s cap amount s1 Hbytes E1) as [H1 _].
    rewrite H1 in Hbytes. apply Forall_app_r in Hbytes.
    pose proof (take_data_sound s1 proxy s2 Hbytes Hproxy E2) as H2.
    rewrite H2 in Hbytes. apply Forall_app_r in Hbytes.
    pose proof (take_count_sound s2 2 s3 E3) as H3.
    rewrite H3 in Hbytes. apply Forall_app_r in Hbytes.
    pose proof (take_data_sound s3 m s4 Hbytes Hm' E4) as H4.
    rewrite H4 in Hbytes. apply Forall_app_r in Hbytes.
    destruct (take_target_sound s4 target s6 Hbytes E5) as [H5 _].
    rewrite H1, H2, H3, H4, H5. cbn [script_of call_amount].
    cbn [app]. rewrite !app_assoc. reflexivity.
  - assert (Hr : small r) by (cbn in Hkind; exact Hkind).
    assert (Hm' : small m) by (cbn in Hm; exact Hm).
    destruct (targs =? 4)%nat eqn:Ht4; cbv beta iota zeta in H.
    + destruct s as [|op s0]; [discriminate|].
      destruct (op =? 16) eqn:Hop; [|discriminate].
      cbv beta iota zeta in H.
      destruct (take_amount s0 cap) as [[amount s1]|] eqn:E1; [|discriminate].
      destruct (take_data s1 r) as [s2|] eqn:E2; [|discriminate].
      destruct (take_data s2 proxy) as [s3|] eqn:E3; [|discriminate].
      destruct (take_count s3 targs) as [s4|] eqn:E4; [|discriminate].
      destruct (take_data s4 m) as [s5|] eqn:E5; [|discriminate].
      destruct (take_target s5 target) as [s6|] eqn:E6; [|discriminate].
      injection H as Hk. rewrite <- Hk.
      assert (Hbytes0 : Forall (fun b => b < 256) s0).
      { inversion Hbytes as [|? ? _ Hrest]; subst. exact Hrest. }
      destruct (take_amount_sound s0 cap amount s1 Hbytes0 E1) as [H1 _].
      rewrite H1 in Hbytes0. apply Forall_app_r in Hbytes0.
      pose proof (take_data_sound s1 r s2 Hbytes0 Hr E2) as H2.
      rewrite H2 in Hbytes0. apply Forall_app_r in Hbytes0.
      pose proof (take_data_sound s2 proxy s3 Hbytes0 Hproxy E3) as H3.
      rewrite H3 in Hbytes0. apply Forall_app_r in Hbytes0.
      pose proof (take_count_sound s3 targs s4 E4) as H4.
      rewrite H4 in Hbytes0. apply Forall_app_r in Hbytes0.
      pose proof (take_data_sound s4 m s5 Hbytes0 Hm' E5) as H5.
      rewrite H5 in Hbytes0. apply Forall_app_r in Hbytes0.
      destruct (take_target_sound s5 target s6 Hbytes0 E6) as [H6 _].
      apply N.eqb_eq in Hop. subst op.
      rewrite H1, H2, H3, H4, H5, H6. cbn [script_of call_amount]. rewrite Ht4.
      cbn [app]. rewrite !app_assoc. reflexivity.
    + destruct (take_amount s cap) as [[amount s1]|] eqn:E1; [|discriminate].
      destruct (take_data s1 r) as [s2|] eqn:E2; [|discriminate].
      destruct (take_data s2 proxy) as [s3|] eqn:E3; [|discriminate].
      destruct (take_count s3 targs) as [s4|] eqn:E4; [|discriminate].
      destruct (take_data s4 m) as [s5|] eqn:E5; [|discriminate].
      destruct (take_target s5 target) as [s6|] eqn:E6; [|discriminate].
      injection H as Hk. rewrite <- Hk.
      destruct (take_amount_sound s cap amount s1 Hbytes E1) as [H1 _].
      rewrite H1 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_data_sound s1 r s2 Hbytes Hr E2) as H2.
      rewrite H2 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_data_sound s2 proxy s3 Hbytes Hproxy E3) as H3.
      rewrite H3 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_count_sound s3 targs s4 E4) as H4.
      rewrite H4 in Hbytes. apply Forall_app_r in Hbytes.
      pose proof (take_data_sound s4 m s5 Hbytes Hm' E5) as H5.
      rewrite H5 in Hbytes. apply Forall_app_r in Hbytes.
      destruct (take_target_sound s5 target s6 Hbytes E6) as [H6 _].
      rewrite H1, H2, H3, H4, H5, H6. cbn [script_of call_amount]. rewrite Ht4.
      cbn [app]. rewrite !app_assoc. reflexivity.
Qed.
Print Assumptions recognize_sound.
