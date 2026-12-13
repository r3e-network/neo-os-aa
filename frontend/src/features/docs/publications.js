// Use static URL imports so missing editions fail the build and file bytes stay out of JS.
import accountENPaper from '@repo/docs/Neo-SmartAccount-Whitepaper-en-US.pdf?url&no-inline';
import accountENDeck from '@repo/docs/Neo-SmartAccount-Protocol-Design-en-US.pptx?url&no-inline';
import accountENScript from '@repo/docs/Neo-SmartAccount-Protocol-Design-en-US.script.md?url&no-inline';
import accountZHPaper from '@repo/docs/Neo-SmartAccount-Whitepaper-zh-CN.pdf?url&no-inline';
import accountZHDeck from '@repo/docs/Neo-SmartAccount-Protocol-Design-zh-CN.pptx?url&no-inline';
import accountZHScript from '@repo/docs/Neo-SmartAccount-Protocol-Design-zh-CN.script.md?url&no-inline';
import signaturesENPaper from '@repo/docs/Neo-Post-Quantum-Whitepaper-en-US.pdf?url&no-inline';
import signaturesENDeck from '@repo/docs/Neo-Post-Quantum-Protocol-Design-en-US.pptx?url&no-inline';
import signaturesENScript from '@repo/docs/Neo-Post-Quantum-Protocol-Design-en-US.script.md?url&no-inline';
import signaturesZHPaper from '@repo/docs/Neo-Post-Quantum-Whitepaper-zh-CN.pdf?url&no-inline';
import signaturesZHDeck from '@repo/docs/Neo-Post-Quantum-Protocol-Design-zh-CN.pptx?url&no-inline';
import signaturesZHScript from '@repo/docs/Neo-Post-Quantum-Protocol-Design-zh-CN.script.md?url&no-inline';

const sources = {
  'SmartAccount': {
    'en-US': [accountENPaper, accountENDeck, accountENScript],
    'zh-CN': [accountZHPaper, accountZHDeck, accountZHScript],
  },
  'Post-Quantum': {
    'en-US': [signaturesENPaper, signaturesENDeck, signaturesENScript],
    'zh-CN': [signaturesZHPaper, signaturesZHDeck, signaturesZHScript],
  },
};

export function publicationFiles(protocol, locale) {
  const language = locale === 'zh-CN' ? 'zh-CN' : 'en-US';
  const [paper, deck, script] = sources[protocol][language];
  const prefix = `Neo-${protocol}`;
  return [
    { type: 'paper', url: paper, filename: `${prefix}-Whitepaper-${language}.pdf` },
    { type: 'deck', url: deck, filename: `${prefix}-Protocol-Design-${language}.pptx` },
    { type: 'script', url: script, filename: `${prefix}-Protocol-Design-${language}.script.md` },
  ];
}
