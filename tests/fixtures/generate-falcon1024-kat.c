/* Public test vector only. Link with the PQClean Falcon-padded-1024 clean implementation. */
#include "api.h"
#include "fips202.h"
#include "randombytes.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

/* The test driver supplies reproducible key, nonce and sampler bytes to PQClean. */
int randombytes(uint8_t *out, size_t length) {
    static size_t call;
    const size_t sizes[] = { 48, 40, 48 };
    if (call >= 3 || length != sizes[call]) abort();
    if (call == 0) {
        const char domain[] = "neo-pq-falcon1024/v1";
        uint8_t input[sizeof domain + 32];
        input[0] = sizeof domain - 1;
        memcpy(input + 1, domain, sizeof domain - 1);
        for (size_t i = 0; i < 32; i++) input[sizeof domain + i] = (uint8_t)i;
        shake256(out, length, input, sizeof input);
    } else {
        for (size_t i = 0; i < length; i++) out[i] = (uint8_t)(i + (call == 1 ? 0 : 40));
    }
    call++;
    return 0;
}

int main(int argc, char **argv) {
    uint8_t digest[32], pk[PQCLEAN_FALCONPADDED1024_CLEAN_CRYPTO_PUBLICKEYBYTES];
    uint8_t sk[PQCLEAN_FALCONPADDED1024_CLEAN_CRYPTO_SECRETKEYBYTES];
    uint8_t sig[PQCLEAN_FALCONPADDED1024_CLEAN_CRYPTO_BYTES];
    size_t len;
    if (argc != 2) return EXIT_FAILURE;
    for (size_t i = 0; i < sizeof digest; i++) digest[i] = (uint8_t)(31 - i);
    if (PQCLEAN_FALCONPADDED1024_CLEAN_crypto_sign_keypair(pk, sk) ||
        PQCLEAN_FALCONPADDED1024_CLEAN_crypto_sign_signature(sig, &len, digest, sizeof digest, sk) ||
        len != sizeof sig ||
        PQCLEAN_FALCONPADDED1024_CLEAN_crypto_sign_verify(sig, len, digest, sizeof digest, pk))
        return EXIT_FAILURE;
    sig[1] ^= 1;
    if (!PQCLEAN_FALCONPADDED1024_CLEAN_crypto_sign_verify(sig, len, digest, sizeof digest, pk))
        return EXIT_FAILURE;
    sig[1] ^= 1;
    FILE *out = fopen(argv[1], "wb");
    if (!out) return EXIT_FAILURE;
    int ok = fwrite(digest, sizeof digest, 1, out) && fwrite(pk, sizeof pk, 1, out) &&
             fwrite(sig, sizeof sig, 1, out);
    return fclose(out) == 0 && ok ? EXIT_SUCCESS : EXIT_FAILURE;
}
