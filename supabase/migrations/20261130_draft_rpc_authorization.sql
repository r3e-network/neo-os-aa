-- Close the anonymous draft-RPC authorization bypass.
--
-- The six security-definer draft functions below retained PostgreSQL's default
-- PUBLIC execute grant after the AA->SA rename. Revoking from anon alone does
-- not remove that grant, so any caller holding the public share slug could
-- execute them. patch_sa_draft_metadata additionally returned the complete
-- row, disclosing operator_slug, and performed no authorization check at all.
--
-- Operator mutations are capability-authorized by the operator slug. The
-- metadata patcher now requires it and answers with the operator view only, so
-- no RPC response carries operator_slug unless the caller already holds it.

revoke execute on function public.patch_sa_draft_metadata(text, jsonb)
  from public, anon, authenticated;
revoke execute on function public.set_sa_draft_status(text, text, text)
  from public, anon, authenticated;
revoke execute on function public.set_sa_draft_relay_preflight(text, text, jsonb)
  from public, anon, authenticated;
revoke execute on function public.append_sa_draft_submission_receipt(text, text, jsonb)
  from public, anon, authenticated;
revoke execute on function public.rotate_sa_draft_collaboration_slug(text, text)
  from public, anon, authenticated;
revoke execute on function public.rotate_sa_draft_operator_slug(text, text)
  from public, anon, authenticated;

-- The metadata patch is an operator mutation like the five above: same access
-- helper, same row lock, same operator-scoped serialization.
create or replace function public.patch_sa_draft_metadata(p_share_slug text, p_access_slug text, p_metadata_patch jsonb)
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  draft_row public.sa_transaction_drafts;
begin
  draft_row := public.require_sa_draft_operator_access(p_share_slug, p_access_slug);

  -- Re-select with FOR UPDATE to prevent lost updates on metadata.
  select * into draft_row
  from public.sa_transaction_drafts
  where draft_id = draft_row.draft_id
  for update;

  update public.sa_transaction_drafts
  set metadata = coalesce(draft_row.metadata, '{}'::jsonb) || coalesce(p_metadata_patch, '{}'::jsonb)
  where draft_id = draft_row.draft_id
  returning * into draft_row;

  return public.serialize_sa_transaction_draft(draft_row, 'operate', p_access_slug);
end;
$$;

revoke execute on function public.patch_sa_draft_metadata(text, text, jsonb)
  from public, anon, authenticated;

-- The two-argument shape must not survive a replay.
drop function if exists public.patch_sa_draft_metadata(text, jsonb);
