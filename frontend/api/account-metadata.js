import { createClient } from '@supabase/supabase-js';
import { checkRateLimit, resolveClientIp, resolveRateLimitFailure, sanitizeError } from './rateLimiter.js';

function getServiceSupabaseClient() {
  const url = process.env.SUPABASE_URL || process.env.VITE_SUPABASE_URL || '';
  const serviceRoleKey = process.env.SUPABASE_SERVICE_ROLE_KEY || '';
  if (!url || !serviceRoleKey) return null;
  return createClient(url, serviceRoleKey, {
    auth: { autoRefreshToken: false, persistSession: false, detectSessionInUrl: false },
  });
}

function getAllowedOrigins() {
  if (process.env.ALLOWED_ORIGINS) {
    return process.env.ALLOWED_ORIGINS.split(',').map(o => o.trim()).filter(Boolean);
  }
  if (process.env.ALLOWED_ORIGIN) {
    return [process.env.ALLOWED_ORIGIN];
  }
  // Default to the app's own Vercel-hosted origin
  const vercelUrl = process.env.VERCEL_URL;
  if (vercelUrl) {
    return [`https://${vercelUrl}`];
  }
  return [];
}

function isOriginAllowed(origin, allowedOrigins) {
  if (!origin) return false;
  return allowedOrigins.includes(origin);
}

function setCorsHeaders(req, res) {
  const allowedOrigins = getAllowedOrigins();
  const origin = req.headers.origin;
  if (allowedOrigins.length > 0 && isOriginAllowed(origin, allowedOrigins)) {
    res.setHeader('Access-Control-Allow-Origin', origin);
    res.setHeader('Vary', 'Origin');
  }
  res.setHeader('Access-Control-Allow-Methods', 'POST, OPTIONS');
  res.setHeader('Access-Control-Allow-Headers', 'Content-Type');
}

export default async function handler(req, res) {
  setCorsHeaders(req, res);
  if (req.method === 'OPTIONS') return res.status(200).end();
  if (req.method !== 'POST') return res.status(405).json({ error: 'Method not allowed' });

  const { action } = req.body || {};
  if (action === 'upsert') {
    return res.status(410).json({
      error: 'account_metadata_write_retired',
      message: 'Legacy account-control proofs are no longer accepted. Native v5 metadata writes are not available.',
    });
  }

  const clientIp = resolveClientIp(req);
  const rate = await checkRateLimit(clientIp);
  if (!rate.allowed) {
    const failure = resolveRateLimitFailure(rate);
    if (failure.retryAfter) res.setHeader('Retry-After', String(failure.retryAfter));
    return res.status(failure.statusCode).json({
      error: failure.error === 'client_identity_unavailable' ? failure.error : 'Rate limit exceeded',
    });
  }

  const supabase = getServiceSupabaseClient();
  if (!supabase) return res.status(500).json({ error: 'Service unavailable' });

  try {
    if (action === 'get') {
      const { accountIdHash } = req.body;
      if (!accountIdHash) return res.status(400).json({ error: 'accountIdHash required' });

      const { data, error } = await supabase
        .from('sa_account_metadata')
        .select('description, logo_url, metadata_uri, updated_at')
        .eq('account_id_hash', accountIdHash)
        .maybeSingle();

      if (error) throw error;
      return res.status(200).json({ ok: true, metadata: data || { description: '', logo_url: '', metadata_uri: '', updated_at: null } });
    }

    if (action === 'getBatch') {
      const { accountIdHashes } = req.body;
      if (!Array.isArray(accountIdHashes) || accountIdHashes.length === 0) {
        return res.status(400).json({ error: 'accountIdHashes array required' });
      }
      if (accountIdHashes.length > 50) {
        return res.status(400).json({ error: 'Maximum 50 hashes per batch' });
      }

      const { data, error } = await supabase
        .from('sa_account_metadata')
        .select('account_id_hash, description, logo_url, metadata_uri')
        .in('account_id_hash', accountIdHashes);

      if (error) throw error;

      const map = {};
      for (const row of data || []) {
        map[row.account_id_hash] = { description: row.description, logo_url: row.logo_url, metadata_uri: row.metadata_uri };
      }
      return res.status(200).json({ ok: true, map });
    }

    return res.status(400).json({ error: 'Unknown action' });
  } catch (err) {
    console.error('[account-metadata]', err);
    return res.status(500).json({ error: sanitizeError(err) });
  }
}
