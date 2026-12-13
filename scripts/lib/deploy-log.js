function decodeContractHash(byteStringBase64) {
  if (!byteStringBase64) return null;
  const bytes = Buffer.from(byteStringBase64, 'base64');
  return bytes.length ? `0x${bytes.reverse().toString('hex')}` : null;
}

function extractDeployedContractHash(appLog) {
  const execution = appLog?.executions?.[0];
  if (!execution) return null;

  const deployNotification = (execution.notifications || []).find(
    notification => notification?.eventname === 'Deploy'
      && Array.isArray(notification?.state?.value)
      && notification.state.value[0]?.type === 'ByteString',
  );
  const hash = deployNotification?.state?.value?.[0]?.value;
  if (hash) return decodeContractHash(hash);

  const deployedHashItem = execution.stack?.[0]?.value?.[2];
  return deployedHashItem?.type === 'ByteString' ? decodeContractHash(deployedHashItem.value) : null;
}

module.exports = { extractDeployedContractHash };
