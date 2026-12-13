From Coq Require Import Lists.List Bool.Bool Arith.PeanoNat NArith.NArith Lia.
Require Import SmartAccountWitnessFirst SmartAccountPostQuantum.
Import ListNotations.

(* A relocation replaces the single verified MemberRef operand with 0 for
   Math.Max(UInt64,UInt64) and 1 for BitOperations.PopCount(UInt32). *)
Definition quorum_il := [2;4;31;31;95;99;45;10;2;40;1;0;0;0;3;254;1;42;22;42].
Definition push_il := [2;2;32;255;0;0;0;49;14;2;32;255;255;0;0;49;3;27;43;4;25;43;1;24;88;42].
Definition clock_il := [3;22;53;7;32;152;58;0;0;43;1;3;10;2;110;32;152;58;0;0;106;
                        90;6;110;88;23;106;89;6;110;92;11;2;110;7;40;0;0;0;0;136;42].

Local Open Scope N_scope.
Definition u32 := 2 ^ 32.
Definition u64 := 2 ^ 64.
Inductive outcome := Returned (v : N) | Overflow | Unsupported.

Fixpoint mask_bits (n : nat) (x : N) : list bool :=
  match n with
  | O => []
  | S k => N.odd x :: mask_bits k (N.div2 x)
  end.

Definition ones_in (bs : list bool) := length (filter (fun b => b) bs).
Definition pop32 (x : N) := N.of_nat (ones_in (mask_bits 32 x)).
Definition le32 (a b c d : nat) :=
  N.of_nat a + 256 * (N.of_nat b + 256 * (N.of_nat c + 256 * N.of_nat d)).

(* Raw CIL byte offsets, unsigned values, stack top first. Only the three
   typed bodies above are interpreted. All short branches go forward.
   Signed comparisons and sign extensions see nonnegative Int32 values.
   Addition uses the method's stack width. Other arithmetic here is UInt64.
   The only shr input is zero-extended UInt16, with shift masked by 31. *)
Fixpoint run (fuel : nat) (code : list nat) (args stack : list N) (l0 l1 width : N) : outcome :=
  match fuel with
  | O => Unsupported
  | S k =>
    let go := fun ip st => run k ip args st l0 l1 width in
    match code, stack with
    | 2%nat :: r, _ => go r (nth 0 args 0 :: stack)
    | 3%nat :: r, _ => go r (nth 1 args 0 :: stack)
    | 4%nat :: r, _ => go r (nth 2 args 0 :: stack)
    | 6%nat :: r, _ => go r (l0 :: stack)
    | 7%nat :: r, _ => go r (l1 :: stack)
    | 10%nat :: r, x :: s => run k r args s x l1 width
    | 11%nat :: r, x :: s => run k r args s l0 x width
    | 22%nat :: r, _ => go r (0 :: stack)
    | 23%nat :: r, _ => go r (1 :: stack)
    | 24%nat :: r, _ => go r (2 :: stack)
    | 25%nat :: r, _ => go r (3 :: stack)
    | 27%nat :: r, _ => go r (5 :: stack)
    | 31%nat :: a :: r, _ => go r (N.of_nat a :: stack)
    | 32%nat :: a :: b :: c :: d :: r, _ => go r (le32 a b c d :: stack)
    | 40%nat :: 0%nat :: 0%nat :: 0%nat :: 0%nat :: r, y :: x :: s => go r (N.max x y :: s)
    | 40%nat :: 1%nat :: 0%nat :: 0%nat :: 0%nat :: r, x :: s => go r (pop32 x :: s)
    | 42%nat :: _, [x] => Returned x
    | 43%nat :: d :: r, _ => go (skipn d r) stack
    | 45%nat :: d :: r, x :: s => if x =? 0 then go r s else go (skipn d r) s
    | 49%nat :: d :: r, y :: x :: s => if x <=? y then go (skipn d r) s else go r s
    | 53%nat :: d :: r, y :: x :: s => if x <=? y then go r s else go (skipn d r) s
    | 88%nat :: r, y :: x :: s => go r ((x + y) mod width :: s)
    | 89%nat :: r, y :: x :: s => go r ((x + u64 - y) mod u64 :: s)
    | 90%nat :: r, y :: x :: s => go r ((x * y) mod u64 :: s)
    | 92%nat :: r, y :: x :: s => if y =? 0 then Unsupported else go r (x / y :: s)
    | 95%nat :: r, y :: x :: s => go r (N.land x y :: s)
    | 99%nat :: r, y :: x :: s => go r (N.shiftr x (N.land y 31) :: s)
    | 106%nat :: r, _ | 110%nat :: r, _ => go r stack
    | 136%nat :: r, x :: s => if x <? u32 then go r (x :: s) else Overflow
    | 254%nat :: 1%nat :: r, y :: x :: s => go r (N.b2n (x =? y) :: s)
    | _, _ => Unsupported
    end
  end.

Definition execute (code : list nat) (args : list N) (width : N) :=
  run (length code) code args [] 0 0 width.

Theorem cil_push_size :
  forall n, n <= INVOCATION_LIMIT ->
    execute push_il [n] u32 = Returned (pushed_bytes n).
Proof.
  intros n H. unfold INVOCATION_LIMIT in H. unfold pushed_bytes.
  change (execute push_il [n] u32) with (if n <=? 255 then Returned ((n + 2) mod u32)
           else if n <=? 65535 then Returned ((n + 3) mod u32)
           else Returned ((n + 5) mod u32)).
  destruct (n <=? 255), (n <=? 65535); rewrite N.mod_small; try reflexivity; unfold u32; lia.
Qed.
Print Assumptions cil_push_size.

Definition narrow (x : N) := if x <? u32 then Returned x else Overflow.
Definition clock_result (base ms : N) :=
  let product := (base * 15000) mod u64 in
  let sum := (product + ms) mod u64 in
  let numerator := (sum + u64 - 1) mod u64 in
  if ms =? 0 then Unsupported else narrow (N.max base (numerator / ms)).

Lemma cil_clock_arithmetic :
  forall base ms, base < u32 -> 0 < ms < u32 ->
    clock_result base ms = narrow (N.max base ((base * 15000 + ms - 1) / ms)).
Proof.
  intros base ms B M. unfold clock_result.
  unfold u32 in B,M. unfold u64.
  rewrite (N.mod_small (base * 15000)) by lia.
  rewrite (N.mod_small (base * 15000 + ms)) by lia.
  replace (base * 15000 + ms + 2 ^ 64 - 1)
    with (base * 15000 + ms - 1 + 1 * 2 ^ 64) by lia.
  rewrite N.Div0.mod_add. rewrite N.mod_small by lia.
  assert (ms =? 0 = false) as E by (apply N.eqb_neq; lia). now rewrite E.
Qed.
Print Assumptions cil_clock_arithmetic.

Theorem cil_timelock :
  forall base ms, base < u32 -> ms < u32 ->
    execute clock_il [base; ms] u64 = narrow (effective_timelock_blocks base ms).
Proof.
  intros base ms B M.
  change (execute clock_il [base; ms] u64) with
    (if ms <=? 0 then clock_result base 15000 else clock_result base ms).
  unfold effective_timelock_blocks, BASELINE_MS_PER_BLOCK.
  destruct (ms <=? 0) eqn:E.
  - apply N.leb_le in E. assert (ms = 0) by lia. subst.
    rewrite N.eqb_refl. apply cil_clock_arithmetic; [assumption|split; reflexivity].
  - apply N.leb_gt in E.
    assert (ms =? 0 = false) as F by (apply N.eqb_neq; lia). rewrite F.
    apply cil_clock_arithmetic; lia.
Qed.
Print Assumptions cil_timelock.

Lemma selected_ones :
  forall (A : Type) (xs : list A) bs, length bs = length xs ->
    length (select_positions bs xs) = ones_in bs.
Proof.
  intros A xs. induction xs as [|x xs IH]; intros [|b bs] L; try discriminate.
  - reflexivity.
  - simpl in L. injection L as L. specialize (IH bs L).
    unfold ones_in in *. destruct b; simpl; now rewrite IH.
Qed.
Print Assumptions selected_ones.

Lemma bits_length :
  forall n x, length (mask_bits n x) = n.
Proof.
  induction n; intro x; simpl; auto.
Qed.
Print Assumptions bits_length.

Lemma shr_next :
  forall x n, N.shiftr x (N.of_nat (S n)) = N.shiftr (N.div2 x) (N.of_nat n).
Proof.
  intros. rewrite N.div2_spec, N.shiftr_shiftr, Nat2N.inj_succ.
  now rewrite N.add_1_l.
Qed.
Print Assumptions shr_next.

Lemma pop_fits :
  forall n w x, (n <= w)%nat -> N.shiftr x (N.of_nat n) = 0 ->
    ones_in (mask_bits w x) = ones_in (mask_bits n x).
Proof.
  induction n as [|n IH]; intros w x B H.
  - rewrite N.shiftr_0_r in H. subst. clear B. induction w; simpl; auto.
  - destruct w as [|w]; [lia|]. rewrite shr_next in H.
    specialize (IH w (N.div2 x) (ltac:(lia)) H).
    unfold ones_in in *. cbn [mask_bits filter]. destruct (N.odd x); simpl; congruence.
Qed.
Print Assumptions pop_fits.

Theorem cil_quorum_exact :
  forall (A : Type) (xs : list A) m x,
    (length xs <= 10)%nat -> (m <= length xs)%nat -> x < 2 ^ 16 ->
    (execute quorum_il [x; N.of_nat m; N.of_nat (length xs)] u32 = Returned 1 <->
     N.shiftr x (N.of_nat (length xs)) = 0 /\
     length (select_positions (mask_bits (length xs) x) xs) = m).
Proof.
  intros A xs m x B M X. set (n := length xs) in *.
  change (execute quorum_il [x; N.of_nat m; N.of_nat n] u32) with
    (if N.shiftr x (N.land (N.land (N.of_nat n) 31) 31) =? 0
     then Returned (N.b2n (pop32 x =? N.of_nat m)) else Returned 0).
  assert (L : N.land (N.of_nat n) 31 = N.of_nat n).
  { change (N.land (N.of_nat n) (N.ones 5) = N.of_nat n).
    rewrite N.land_ones, N.mod_small; [reflexivity|lia]. }
  rewrite L, L. destruct (N.shiftr x (N.of_nat n) =? 0) eqn:E.
  - apply N.eqb_eq in E. rewrite selected_ones by apply bits_length.
    unfold pop32. rewrite (pop_fits n 32 x (ltac:(lia)) E).
    destruct (N.of_nat (ones_in (mask_bits n x)) =? N.of_nat m) eqn:F.
    + apply N.eqb_eq in F. split; [intro; split; [assumption|lia]|reflexivity].
    + apply N.eqb_neq in F. split; [discriminate|intros [_ H]; lia].
  - apply N.eqb_neq in E. split; [discriminate|tauto].
Qed.
Print Assumptions cil_quorum_exact.

Theorem cil_pq_selection :
  forall (A : Type) (p : A -> bool) (xs : list A) m x,
    (length xs <= 10)%nat -> (m <= length xs)%nat -> x < 2 ^ 16 ->
    (length (filter (fun a => negb (p a)) xs) < m)%nat ->
    execute quorum_il [x; N.of_nat m; N.of_nat (length xs)] u32 = Returned 1 ->
    existsb p (select_positions (mask_bits (length xs) x) xs) = true.
Proof.
  intros A p xs m x B M X C E. apply (exact_mask_criterion A p xs m) in C.
  apply (cil_quorum_exact A xs m x B M X) in E.
  apply C; [apply bits_length | exact (proj2 E)].
Qed.
Print Assumptions cil_pq_selection.

Fixpoint encode_mask (bs : list bool) : N :=
  match bs with
  | [] => 0
  | b :: tail => if b then N.succ_double (encode_mask tail) else N.double (encode_mask tail)
  end.

Lemma mask_inverse :
  forall bs, encode_mask bs < 2 ^ N.of_nat (length bs) /\
    mask_bits (length bs) (encode_mask bs) = bs.
Proof.
  induction bs as [|b bs [B I]]; [split; reflexivity|].
  cbn [length encode_mask mask_bits]. rewrite Nat2N.inj_succ, N.pow_succ_r by lia.
  destruct b; split.
  - rewrite N.succ_double_spec. lia.
  - rewrite N.div2_succ_double, I. destruct (encode_mask bs); reflexivity.
  - rewrite N.double_spec. lia.
  - rewrite N.div2_double, I. destruct (encode_mask bs); reflexivity.
Qed.
Print Assumptions mask_inverse.

Theorem cil_pq_iff :
  forall (A : Type) (p : A -> bool) (xs : list A) m,
    (length xs <= 10)%nat -> (m <= length xs)%nat ->
    ((length (filter (fun a => negb (p a)) xs) < m)%nat <->
     forall x, x < 2 ^ 16 ->
       execute quorum_il [x; N.of_nat m; N.of_nat (length xs)] u32 = Returned 1 ->
       existsb p (select_positions (mask_bits (length xs) x) xs) = true).
Proof.
  intros A p xs m B M. split.
  - intros C x X E. exact (cil_pq_selection A p xs m x B M X C E).
  - intros All. apply (exact_mask_criterion A p xs m).
    intros bits L Size. destruct (mask_inverse bits) as [Bound Inverse].
    rewrite L in Bound, Inverse.
    assert (X : encode_mask bits < 2 ^ 16).
    { eapply N.lt_le_trans; [exact Bound|]. apply N.pow_le_mono_r; lia. }
    specialize (All (encode_mask bits) X).
    rewrite <- Inverse. apply All. apply (cil_quorum_exact A xs m _ B M X).
    split; [rewrite N.shiftr_div_pow2; now apply N.div_small|now rewrite Inverse].
Qed.
Print Assumptions cil_pq_iff.
