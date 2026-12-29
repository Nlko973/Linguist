using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Linguist
{
    internal sealed class ProjectMetadata
    {
        private const string ApiRoot = "https://api.github.com";
        private const string Repository = "Nlko973/Linguist";
        private const string RepositoryApi = ApiRoot + "/repos/" + Repository;
        private const string ContributorsApi = RepositoryApi + "/contributors?anon=true&per_page=1";
        private const string IssuesApi = ApiRoot + "/search/issues?q=repo%3ANlko973%2FLinguist+is%3Aissue+is%3Aopen&per_page=1";
        private const string AvatarUrl = "https://avatars.githubusercontent.com/u/138169082?v=4&s=160";
        private const int AvatarLimit = 64 * 1024;
        private static readonly HttpClient Client = CreateClient();
        private static readonly Regex LastPage = new Regex(@"<[^>]*[?&]page=([0-9]+)(?:&[^>]*)?>\s*;\s*rel=""last""",
            RegexOptions.CultureInvariant);

        public static ProjectMetadata Offline { get; } = new ProjectMetadata(
            "A lightweight Windows app for visualizing programming languages in local folders using GitHub Linguist data.",
            stars: 0, forks: 0, issues: 0, contributors: 1);

        public string Description { get; }
        public int Stars { get; }
        public int Forks { get; }
        public int Issues { get; }
        public int Contributors { get; }
        public byte[] Avatar { get; }

        private ProjectMetadata(string description, int stars, int forks, int issues, int contributors, byte[] avatar = null)
        {
            Description = description;
            Stars = stars;
            Forks = forks;
            Issues = issues;
            Contributors = contributors;
            Avatar = avatar;
        }

        public static Task<ProjectMetadata> TryFetchAsync(CancellationToken token) => TryFetchAsync(Client, token);

        internal static async Task<ProjectMetadata> TryFetchAsync(HttpClient client, CancellationToken token)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromSeconds(4));
                try
                {
                    if (deadline.IsCancellationRequested)
                        return null;

                    var repositoryTask = client.GetAsync(RepositoryApi, deadline.Token);
                    var contributorsTask = client.GetAsync(ContributorsApi, deadline.Token);
                    var avatarTask = TryFetchAvatarAsync(client, deadline.Token);
                    try
                    {
                        await Task.WhenAll(repositoryTask, contributorsTask).ConfigureAwait(false);
                        var repository = await ReadJsonAsync<RepositoryResponse>(repositoryTask.Result).ConfigureAwait(false);
                        var contributors = await CountContributorsAsync(contributorsTask.Result).ConfigureAwait(false);
                        if (!string.Equals(repository.Name, Repository, StringComparison.OrdinalIgnoreCase) ||
                            repository.Stars < 0 || repository.Forks < 0 || repository.OpenIssuesAndPullRequests < 0)
                            return null;

                        int issues = 0;
                        if (repository.HasIssues && repository.OpenIssuesAndPullRequests > 0)
                        {
                            using (var response = await client.GetAsync(IssuesApi, deadline.Token).ConfigureAwait(false))
                            {
                                var search = await ReadJsonAsync<IssueSearchResponse>(response).ConfigureAwait(false);
                                if (search.Incomplete || search.Total < 0)
                                    return null;
                                issues = search.Total;
                            }
                        }

                        var avatar = await avatarTask.ConfigureAwait(false);
                        return deadline.IsCancellationRequested ? null : new ProjectMetadata(
                            string.IsNullOrWhiteSpace(repository.Description) ? Offline.Description : repository.Description.Trim(),
                            repository.Stars, repository.Forks, issues, contributors, avatar);
                    }
                    finally
                    {
                        if (repositoryTask.Status == TaskStatus.RanToCompletion)
                            repositoryTask.Result.Dispose();
                        if (contributorsTask.Status == TaskStatus.RanToCompletion)
                            contributorsTask.Result.Dispose();
                        deadline.Cancel();
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException ||
                                           ex is SerializationException || ex is InvalidOperationException || ex is IOException)
                {
                    return null;
                }
            }
        }

        private static async Task<byte[]> TryFetchAvatarAsync(HttpClient client, CancellationToken token)
        {
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(HttpMethod.Get, AvatarUrl))
            {
                deadline.CancelAfter(TimeSpan.FromMilliseconds(1800));
                request.Headers.Accept.ParseAdd("image/jpeg");
                request.Headers.Accept.ParseAdd("image/png");
                try
                {
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                        .ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > AvatarLimit)
                            return null;

                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var bytes = new MemoryStream())
                        {
                            var buffer = new byte[4096];
                            int count;
                            while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, deadline.Token)
                                .ConfigureAwait(false)) > 0)
                            {
                                if (bytes.Length + count > AvatarLimit)
                                    return null;
                                bytes.Write(buffer, 0, count);
                            }
                            return bytes.Length > 0 ? bytes.ToArray() : null;
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException ||
                                           ex is IOException || ex is InvalidOperationException)
                {
                    return null;
                }
            }
        }

        private static HttpClient CreateClient()
        {
            var client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseDefaultCredentials = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            })
            {
                MaxResponseContentBufferSize = 1024 * 1024
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Linguist/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            return client;
        }

        private static async Task<int> CountContributorsAsync(HttpResponseMessage response)
        {
            if (response.StatusCode == HttpStatusCode.NoContent)
                return 0;

            var entries = await ReadJsonAsync<ContributorResponse[]>(response).ConfigureAwait(false);
            if (!response.Headers.TryGetValues("Link", out var links))
                return entries.Length;

            // With one contributor per page, the last page number is the total.
            foreach (var link in links)
            {
                var match = LastPage.Match(link);
                if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out var count) && count >= entries.Length)
                    return count;
            }
            throw new SerializationException("GitHub omitted the last page of contributors.");
        }

        private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response) where T : class
        {
            response.EnsureSuccessStatusCode();
            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            {
                var serializer = new DataContractJsonSerializer(typeof(T));
                return serializer.ReadObject(stream) as T
                    ?? throw new SerializationException("Expected a JSON response from GitHub.");
            }
        }

        [DataContract]
        private sealed class RepositoryResponse
        {
            [DataMember(Name = "full_name", IsRequired = true)] public string Name { get; set; }
            [DataMember(Name = "description")] public string Description { get; set; }
            [DataMember(Name = "stargazers_count", IsRequired = true)] public int Stars { get; set; }
            [DataMember(Name = "forks_count", IsRequired = true)] public int Forks { get; set; }
            [DataMember(Name = "open_issues_count", IsRequired = true)] public int OpenIssuesAndPullRequests { get; set; }
            [DataMember(Name = "has_issues", IsRequired = true)] public bool HasIssues { get; set; }
        }

        [DataContract]
        private sealed class ContributorResponse
        {
            [DataMember(Name = "contributions", IsRequired = true)] public int Contributions { get; set; }
        }

        [DataContract]
        private sealed class IssueSearchResponse
        {
            [DataMember(Name = "total_count", IsRequired = true)] public int Total { get; set; }
            [DataMember(Name = "incomplete_results", IsRequired = true)] public bool Incomplete { get; set; }
        }
    }
}
