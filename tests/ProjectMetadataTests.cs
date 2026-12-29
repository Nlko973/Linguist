using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Linguist.Tests
{
    internal static class ProjectMetadataTests
    {
        private const string RepositoryJson = "{\"full_name\":\"Nlko973/Linguist\",\"description\":\"Updated description\"," +
            "\"stargazers_count\":12,\"forks_count\":2,\"has_issues\":true,\"open_issues_count\":7}";
        private const string ContributorsJson = "[{\"login\":\"test-user\",\"contributions\":12}]";

        public static void Run()
        {
            Verify(ProjectMetadata.Offline.Contributors == 1 && ProjectMetadata.Offline.Avatar == null,
                "offline data");

            var live = Fetch(request =>
            {
                var url = request.RequestUri;
                Verify(url.Scheme == "https" && request.Method == HttpMethod.Get, "read-only HTTPS");
                Verify(request.Headers.Authorization == null, "anonymous requests");
                switch (url.AbsolutePath)
                {
                    case "/repos/Nlko973/Linguist":
                        return Json(RepositoryJson);
                    case "/repos/Nlko973/Linguist/contributors":
                        Verify(url.Query.Contains("per_page=1"), "one contributor per page");
                        var response = Json(ContributorsJson);
                        response.Headers.Add("Link", "<https://api.github.com/repositories/123/contributors?per_page=1&page=2>; rel=\"next\", " +
                            "<https://api.github.com/repositories/123/contributors?page=9&per_page=1>; rel=\"last\"");
                        return response;
                    case "/search/issues":
                        Verify(Uri.UnescapeDataString(url.Query).Contains("repo:Nlko973/Linguist+is:issue+is:open"),
                            "only open issues included");
                        return Json("{\"total_count\":4,\"incomplete_results\":false}");
                    case "/u/138169082":
                        Verify(url.Host == "avatars.githubusercontent.com", "fixed avatar provider");
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) };
                    default:
                        throw new InvalidOperationException("Unexpected API route");
                }
            });
            Verify(live != null && live.Description == "Updated description" && live.Stars == 12 && live.Forks == 2 &&
                live.Issues == 4 && live.Contributors == 9 && live.Avatar?.Length == 3, "live snapshot");

            var avatarUnavailable = Fetch(request =>
                request.RequestUri.Host == "avatars.githubusercontent.com" ? new HttpResponseMessage(HttpStatusCode.NotFound) :
                request.RequestUri.AbsolutePath.EndsWith("/contributors", StringComparison.Ordinal) ? Json(ContributorsJson) :
                Json(RepositoryJson.Replace("\"open_issues_count\":7", "\"open_issues_count\":0")));
            Verify(avatarUnavailable != null && avatarUnavailable.Contributors == 1 &&
                avatarUnavailable.Issues == 0 && avatarUnavailable.Avatar == null, "avatar optional");

            var oversizedAvatar = Fetch(request =>
                request.RequestUri.Host == "avatars.githubusercontent.com" ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(new byte[64 * 1024 + 1])
                } :
                request.RequestUri.AbsolutePath.EndsWith("/contributors", StringComparison.Ordinal) ? Json(ContributorsJson) :
                Json(RepositoryJson.Replace("\"open_issues_count\":7", "\"open_issues_count\":0")));
            Verify(oversizedAvatar != null && oversizedAvatar.Avatar == null, "avatar size limit");

            Verify(Fetch(request => request.RequestUri.AbsolutePath == "/repos/Nlko973/Linguist" ?
                Json("{\"description\":\"unexpected schema\"}") : Json(ContributorsJson)) == null, "invalid response falls back");
            Verify(Fetch(request => new HttpResponseMessage(HttpStatusCode.Forbidden)) == null, "rate-limited fallback");
            Verify(Fetch(request => new HttpResponseMessage(HttpStatusCode.MovedPermanently)) == null, "redirect falls back");
            Verify(Fetch(request => throw new HttpRequestException("offline")) == null, "network outage fallback");
            Verify(Fetch(request => throw new Exception("cancelled call must not send requests"), new CancellationToken(true)) == null,
                "cancelled call fallback");
            Verify(Fetch(request => request.RequestUri.AbsolutePath == "/search/issues" ?
                Json("{\"total_count\":4,\"incomplete_results\":true}") :
                request.RequestUri.AbsolutePath.EndsWith("/contributors", StringComparison.Ordinal) ? Json(ContributorsJson) :
                Json(RepositoryJson)) == null, "incomplete search falls back");
            Console.WriteLine("Project metadata passed.");
        }

        private static ProjectMetadata Fetch(Func<HttpRequestMessage, HttpResponseMessage> respond, CancellationToken token = default)
        {
            using (var client = new HttpClient(new StubHandler(respond)))
                return ProjectMetadata.TryFetchAsync(client, token).GetAwaiter().GetResult();
        }

        private static HttpResponseMessage Json(string body) =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        private static void Verify(bool condition, string test)
        {
            if (!condition)
                throw new InvalidOperationException("Project metadata test failed: " + test);
        }

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> respond;

            public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => this.respond = respond;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                try
                {
                    return Task.FromResult(respond(request));
                }
                catch (Exception ex)
                {
                    return Task.FromException<HttpResponseMessage>(ex);
                }
            }
        }
    }
}
