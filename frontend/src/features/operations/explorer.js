export function normalizeTransactionId(value = '') {
  const text = String(value || '').trim();
  if (!text) return '';
  const digits = text.replace(/^0x/i, '');
  return /^[0-9a-f]{64}$/i.test(digits) ? `0x${digits}` : '';
}

export function buildTransactionExplorerUrl(baseUrl = '', txid = '') {
  const normalizedBase = String(baseUrl || '').trim().replace(/\/+$/, '');
  const normalizedTxid = normalizeTransactionId(txid);
  if (!normalizedBase || !normalizedTxid) return '';
  return `${normalizedBase}/${normalizedTxid}`;
}

export function extractLatestTransactionId(entries = []) {
  const items = Array.isArray(entries) ? entries : [];
  const latest = items
    .filter((item) => item?.type === 'broadcast_client' || item?.type === 'broadcast_relay')
    .slice()
    .sort((left, right) => String(right?.createdAt || '').localeCompare(String(left?.createdAt || '')))
    .find((item) => normalizeTransactionId(item?.detail));

  return latest ? normalizeTransactionId(latest.detail) : '';
}
