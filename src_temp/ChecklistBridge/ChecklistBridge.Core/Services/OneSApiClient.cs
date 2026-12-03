using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ChecklistBridge.Core.Models;

namespace ChecklistBridge.Core.Services;

public class OneSApiClient : IOneSApiClient, IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly string _baseUrl;
    private readonly string _serviceRoot;
    private readonly JsonSerializerOptions _jsonOptions;

    public OneSApiClient(string baseUrl, string? username = null, string? password = null, string serviceRoot = "taskchecklist-api", HttpClient? httpClient = null)
    {
        _baseUrl = baseUrl.TrimEnd('/');
        _serviceRoot = serviceRoot.Trim('/');
        _httpClient = httpClient ?? new HttpClient();

        if (!string.IsNullOrEmpty(username))
        {
            var authBytes = Encoding.UTF8.GetBytes($"{username}:{password ?? string.Empty}");
            var base64Auth = Convert.ToBase64String(authBytes);
            _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", base64Auth);
        }

        _httpClient.DefaultRequestHeaders.Accept.Clear();
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };
    }

    private string BuildUrl(string relativePath)
    {
        relativePath = relativePath.TrimStart('/');

        if (_baseUrl.Contains("/hs/", StringComparison.OrdinalIgnoreCase))
        {
            return $"{_baseUrl}/{relativePath}";
        }

        if (_baseUrl.EndsWith("/hs", StringComparison.OrdinalIgnoreCase))
        {
            return $"{_baseUrl}/{_serviceRoot}/{relativePath}";
        }

        return $"{_baseUrl}/hs/{_serviceRoot}/{relativePath}";
    }

    #region Шаблоны чек-листов

    public async Task<List<ChecklistTemplate>> GetChecklistTemplatesAsync(CancellationToken cancellationToken = default)
    {
        var url = BuildUrl("checklists");
        try
        {
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<List<ChecklistTemplate>>(content, _jsonOptions) ?? new List<ChecklistTemplate>();
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка подключения к 1С ({url}): {ex.Message}", ex.StatusCode, ex);
        }
    }

    public async Task<ChecklistTemplate> GetChecklistTemplateAsync(string id, CancellationToken cancellationToken = default)
    {
        var url = BuildUrl($"checklists/{id}");
        try
        {
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ChecklistTemplate>(content, _jsonOptions) 
                   ?? throw new OneSApiException("Не удалось прочитать данные чек-листа.");
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка при запросе чеклиста: {ex.Message}", ex.StatusCode, ex);
        }
    }

    public async Task<ChecklistTemplate> CreateChecklistTemplateAsync(CreateChecklistRequest request, CancellationToken cancellationToken = default)
    {
        var url = BuildUrl("checklists");
        try
        {
            var json = JsonSerializer.Serialize(request, _jsonOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await _httpClient.PostAsync(url, content, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ChecklistTemplate>(responseJson, _jsonOptions)
                   ?? throw new OneSApiException("Не удалось получить созданный чек-лист.");
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка при создании чеклиста в 1С: {ex.Message}", ex.StatusCode, ex);
        }
    }

    public async Task<ChecklistTemplate> UpdateChecklistTemplateAsync(string id, UpdateChecklistRequest request, CancellationToken cancellationToken = default)
    {
        var url = BuildUrl($"checklists/{id}");
        try
        {
            var json = JsonSerializer.Serialize(request, _jsonOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await _httpClient.PostAsync(url, content, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ChecklistTemplate>(responseJson, _jsonOptions)
                   ?? throw new OneSApiException("Не удалось прочитать ответ после обновления.");
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка при обновлении чеклиста: {ex.Message}", ex.StatusCode, ex);
        }
    }

    public async Task<bool> DeleteChecklistTemplateAsync(string id, CancellationToken cancellationToken = default)
    {
        var url = BuildUrl($"checklists/{id}");
        try
        {
            using var response = await _httpClient.DeleteAsync(url, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);
            return true;
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка при удалении чеклиста: {ex.Message}", ex.StatusCode, ex);
        }
    }

    #endregion

    #region Задачи чек-листов

    public async Task<List<ChecklistTask>> GetTasksAsync(CancellationToken cancellationToken = default)
    {
        var url = BuildUrl("tasks");
        try
        {
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<List<ChecklistTask>>(content, _jsonOptions) ?? new List<ChecklistTask>();
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка получения задач: {ex.Message}", ex.StatusCode, ex);
        }
    }

    public async Task<ChecklistTask> GetTaskAsync(string id, CancellationToken cancellationToken = default)
    {
        var url = BuildUrl($"tasks/{id}");
        try
        {
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ChecklistTask>(content, _jsonOptions)
                   ?? throw new OneSApiException("Не удалось прочитать задачу.");
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка при запросе задачи: {ex.Message}", ex.StatusCode, ex);
        }
    }

    public async Task<ChecklistTask> CreateTaskAsync(CreateTaskRequest request, CancellationToken cancellationToken = default)
    {
        var url = BuildUrl("tasks");
        try
        {
            var json = JsonSerializer.Serialize(request, _jsonOptions);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await _httpClient.PostAsync(url, content, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            var responseJson = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ChecklistTask>(responseJson, _jsonOptions)
                   ?? throw new OneSApiException("Не удалось прочитать созданную задачу.");
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка создания задачи в 1С: {ex.Message}", ex.StatusCode, ex);
        }
    }

    public async Task<bool> UpdateTaskAsync(string id, UpdateTaskRequest request, CancellationToken cancellationToken = default)
    {
        var url = BuildUrl($"tasks/{id}");
        try
        {
            var json = JsonSerializer.Serialize(request, _jsonOptions);
            using var requestContent = new StringContent(json, Encoding.UTF8, "application/json");

            using var response = await _httpClient.PostAsync(url, requestContent, cancellationToken);
            await EnsureSuccessOrThrowAsync(response, cancellationToken);

            return true;
        }
        catch (HttpRequestException ex)
        {
            throw new OneSApiException($"Ошибка обновления задачи: {ex.Message}", ex.StatusCode, ex);
        }
    }

    #endregion

    private static async Task EnsureSuccessOrThrowAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;

        string errorDetails;
        try
        {
            errorDetails = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch
        {
            errorDetails = string.Empty;
        }

        var message = $"Сервер 1С вернул код {response.StatusCode} ({response.ReasonPhrase})";
        if (!string.IsNullOrWhiteSpace(errorDetails))
        {
            message += $": {errorDetails}";
        }

        throw new OneSApiException(message, response.StatusCode);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
