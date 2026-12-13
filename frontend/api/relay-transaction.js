export default function handler(req, res) {
  res.setHeader('Cache-Control', 'no-store');
  if (req.method !== 'POST') {
    res.setHeader('Allow', 'POST');
    return res.status(405).json({ error: 'method_not_allowed' });
  }
  return res.status(410).json({
    error: 'smart_account_relay_retired',
    message: 'The previous SmartAccount relay has been retired. This application does not simulate, sponsor, sign, or forward native v5 transactions.',
  });
}
