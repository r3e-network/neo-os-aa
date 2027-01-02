-- Revoke public execute grants on internal draft helper RPCs and bound
-- collaborator JSONB append payloads.

revoke execute on function public.require_sa_draft_collaboration_access(text, text)
  from public, anon, authenticated;
revoke execute on function public.require_sa_draft_operator_access(text, text)
  from public, anon, authenticated;
revoke execute on function public.serialize_sa_transaction_draft(public.sa_transaction_drafts, text, text)
  from public, anon, authenticated;
revoke execute on function public.resolve_sa_draft_access_scope(public.sa_transaction_drafts, text)
  from public, anon, authenticated;
revoke execute on function public.assert_sa_draft_activity_allowed(text, jsonb)
  from public, anon, authenticated;

create or replace function public.append_sa_draft_signature(p_share_slug text, p_access_slug text, p_signature jsonb)
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  draft_row public.sa_transaction_drafts;
  next_signatures jsonb;
  access_scope text;
begin
  if p_signature is null or jsonb_typeof(p_signature) <> 'object' then
    raise exception 'draft_signature_invalid';
  end if;
  if pg_column_size(p_signature) > 4096 then
    raise exception 'draft_signature_too_large';
  end if;

  draft_row := public.require_sa_draft_collaboration_access(p_share_slug, p_access_slug);
  access_scope := public.resolve_sa_draft_access_scope(draft_row, p_access_slug);

  select * into draft_row
  from public.sa_transaction_drafts
  where draft_id = draft_row.draft_id
  for update;

  if exists (
    select 1
    from jsonb_array_elements(coalesce(draft_row.signatures, '[]'::jsonb)) as item
    where item ->> 'kind' = p_signature ->> 'kind'
      and item ->> 'signerId' = p_signature ->> 'signerId'
  ) then
    return public.serialize_sa_transaction_draft(draft_row, access_scope, p_access_slug);
  end if;

  if jsonb_array_length(coalesce(draft_row.signatures, '[]'::jsonb)) >= 100 then
    raise exception 'draft_signatures_limit_reached';
  end if;

  next_signatures := coalesce(draft_row.signatures, '[]'::jsonb) || jsonb_build_array(p_signature);

  update public.sa_transaction_drafts
  set signatures = next_signatures
  where draft_id = draft_row.draft_id
  returning * into draft_row;

  return public.serialize_sa_transaction_draft(draft_row, access_scope, p_access_slug);
end;
$$;

create or replace function public.append_sa_draft_activity(p_share_slug text, p_access_slug text, p_event jsonb)
returns jsonb
language plpgsql
security definer
set search_path = public
as $$
declare
  draft_row public.sa_transaction_drafts;
  next_activity jsonb;
  access_scope text;
begin
  if p_event is null or jsonb_typeof(p_event) <> 'object' then
    raise exception 'draft_activity_event_invalid';
  end if;
  if pg_column_size(p_event) > 4096 then
    raise exception 'draft_activity_event_too_large';
  end if;

  draft_row := public.require_sa_draft_collaboration_access(p_share_slug, p_access_slug);
  access_scope := public.resolve_sa_draft_access_scope(draft_row, p_access_slug);
  perform public.assert_sa_draft_activity_allowed(access_scope, p_event);

  select * into draft_row
  from public.sa_transaction_drafts
  where draft_id = draft_row.draft_id
  for update;

  next_activity := (
    select coalesce(jsonb_agg(value order by ord), '[]'::jsonb)
    from (
      select value, ord
      from jsonb_array_elements(coalesce(draft_row.metadata -> 'activity', '[]'::jsonb) || jsonb_build_array(p_event)) with ordinality as item(value, ord)
      order by ord desc
      limit 100
    ) trimmed
  );

  update public.sa_transaction_drafts
  set metadata = coalesce(draft_row.metadata, '{}'::jsonb) || jsonb_build_object('activity', next_activity)
  where draft_id = draft_row.draft_id
  returning * into draft_row;

  return public.serialize_sa_transaction_draft(draft_row, access_scope, p_access_slug);
end;
$$;
