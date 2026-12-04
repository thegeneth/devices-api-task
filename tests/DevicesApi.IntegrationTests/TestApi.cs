using System.Net;
using System.Net.Http.Json;
using System.Text;
using DevicesApi.Api.Endpoints;
using DevicesApi.Application.Contracts;
using DevicesApi.Domain;

namespace DevicesApi.IntegrationTests;

/// <summary>Small helpers shared by the HTTP tests.</summary>
public abstract class ApiTestBase(DevicesApiFactory factory)
{
    protected const string Url = DeviceEndpoints.BasePath;

    protected DevicesApiFactory Factory { get; } = factory;

    protected HttpClient Client { get; } = factory.CreateClient();

    protected static string UniqueBrand() => $"brand-{Guid.NewGuid():N}";

    protected static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    protected async Task<DeviceResponse> CreateAsync(string name, string brand, DeviceState? state = null)
    {
        var response = await Client.PostJsonAsync(Url, new CreateDeviceRequest(name, brand, state));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadAsAsync<DeviceResponse>())!;
    }

    protected async Task<DeviceResponse> GetAsync(Guid id) =>
        (await Client.GetFromJsonAsync<DeviceResponse>($"{Url}/{id}", DevicesApiFactory.Json))!;

    protected async Task<string> GetETagAsync(Guid id)
    {
        var response = await Client.GetAsync($"{Url}/{id}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return response.Headers.ETag!.ToString();
    }

    protected Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content = null, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        return Client.SendAsync(request);
    }
}
