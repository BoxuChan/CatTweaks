using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace CatTweaks.Helpers;

internal sealed record SupporterInfo(string Nickname, string Message);

internal static class Supporter {
    private const string SupportersUrl = "https://script.google.com/macros/s/AKfycbyv6HqSB9Q0y3OvojXo4my3LUH2U_ZqR89xvFKJFwQpk0DQ-7IdWUN-wJAub1nWMbvM/exec";

    private static readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false });
    internal static readonly string noID = HashID(0UL);

    internal static string HashID(ulong idContent) => Convert.ToHexStringLower(SHA256.HashData(BitConverter.GetBytes(idContent)))[..32];

    private static async Task<string> GetStringWithRedirectAsync(string url) {
        for (var i = 0; i < 5; i++) {
            var response = await http.GetAsync(url).ConfigureAwait(false);

            if ((int) response.StatusCode is 301 or 302 or 303 or 307 or 308) {
                url = response.Headers.Location?.ToString() ?? url;
                continue;
            }

            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        return string.Empty;
    }

    internal static async Task<SupporterInfo?> CheckUser(string idUser) {
        try {
            var url = SupportersUrl + $"?action=checkTester&userId={Uri.EscapeDataString(idUser)}";
            var result = (await GetStringWithRedirectAsync(url).ConfigureAwait(false)).Trim();

            if (string.IsNullOrEmpty(result) || result.Equals("false", StringComparison.OrdinalIgnoreCase)) {
                return null;
            }

            var separator = result.IndexOf('|');

            if (separator < 0) {
                return null;
            }

            return new SupporterInfo(result[..separator], result[(separator + 1)..]);
        } catch {
            return null;
        }
    }
}
