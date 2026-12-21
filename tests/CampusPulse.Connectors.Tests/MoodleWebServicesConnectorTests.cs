using System.Net;
using System.Text;
using CampusPulse.Connectors.Moodle;
using CampusPulse.Core.Abstractions;
using CampusPulse.Core.Connectors;
using CampusPulse.Core.Models;
using CampusPulse.Infrastructure.Network;
using Microsoft.Extensions.Logging.Abstractions;

namespace CampusPulse.Connectors.Tests;

public sealed class MoodleWebServicesConnectorTests
{
    [Fact]
    public void AppendTokenToPluginFileUrl_HandlesQueryStringsCorrectly()
    {
        Uri plain = MoodleWebServicesConnector.AppendTokenToPluginFileUrl(
            "https://lms.miit.edu.mm/webservice/pluginfile.php/12/mod_resource/content/1/slides.pdf",
            "tok123");

        Uri withParam = MoodleWebServicesConnector.AppendTokenToPluginFileUrl(
            "https://lms.miit.edu.mm/webservice/pluginfile.php/12/mod_resource/content/1/slides.pdf?forcedownload=1",
            "tok123");

        Assert.Equal("https://lms.miit.edu.mm/webservice/pluginfile.php/12/mod_resource/content/1/slides.pdf?token=tok123", plain.ToString());
        Assert.Equal("https://lms.miit.edu.mm/webservice/pluginfile.php/12/mod_resource/content/1/slides.pdf?forcedownload=1&token=tok123", withParam.ToString());
    }

    [Fact]
    public async Task CaptivePortalProbe_DetectsUnexpectedRedirectHost()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.Redirect);
            resp.Headers.Location = new Uri("http://10.10.0.1/captive/login");
            return resp;
        });

        var client = new HttpClient(handler);
        var probe = new CaptivePortalNetworkProbe(client);

        NetworkProbeResult result = await probe.ProbeAsync(new Uri("https://lms.miit.edu.mm/login/index.php"));

        Assert.Equal(NetworkReachabilityStatus.CaptivePortalDetected, result.Status);
    }

    [Fact]
    public async Task Connector_AuthenticatesAndParsesCoursesMaterialsGrades_ViaPost()
    {
        var handler = new StubHttpMessageHandler(async req =>
        {
            string url = req.RequestUri!.ToString();
            string body = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync();

            if (url.EndsWith("/login/index.php") && req.Method == HttpMethod.Head)
            {
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            if (url.EndsWith("/login/token.php"))
            {
                if (!body.Contains("username=student1"))
                {
                    return JsonResponse("""{"error":"A required parameter (username) was missing","errorcode":"missingparam"}""");
                }
                return JsonResponse("""{"token":"wstoken_abc","privatetoken":"priv_xyz"}""");
            }

            if (url.Contains("/webservice/rest/server.php"))
            {
                Assert.Equal(HttpMethod.Post, req.Method);
                Assert.DoesNotContain("wstoken=", url); // token must be in POST body, not URL query string
                Assert.Contains("wstoken=wstoken_abc", body);

                if (body.Contains("core_webservice_get_site_info"))
                {
                    return JsonResponse("""
                    {
                      "sitename": "MIIT LMS",
                      "username": "student1",
                      "fullname": "Student One",
                      "userid": 42,
                      "functions": [
                        {"name": "core_course_get_enrolled_courses_by_timeline_classification"},
                        {"name": "core_course_get_contents"},
                        {"name": "gradereport_user_get_grade_items"},
                        {"name": "mod_assign_get_assignments"}
                      ]
                    }
                    """);
                }

                if (body.Contains("core_course_get_enrolled_courses_by_timeline_classification"))
                {
                    Assert.Contains("classification=inprogress", body);
                    return JsonResponse("""
                    {
                      "courses": [
                        {"id": 101, "shortname": "CS401", "fullname": "Distributed Systems", "coursecategory": "2026_Sem1"}
                      ]
                    }
                    """);
                }

                if (body.Contains("core_course_get_contents"))
                {
                    return JsonResponse("""
                    [
                      {
                        "id": 1,
                        "name": "Week 1 Lectures",
                        "section": 1,
                        "modules": [
                          {
                            "id": 55,
                            "name": "Lecture 1 Slides",
                            "modname": "resource",
                            "contents": [
                              {
                                "type": "file",
                                "filename": "Lec01.pdf",
                                "filesize": 1024,
                                "fileurl": "https://lms.miit.edu.mm/webservice/pluginfile.php/99/mod_resource/content/1/Lec01.pdf?forcedownload=1",
                                "timemodified": 1700000000,
                                "mimetype": "application/pdf"
                              }
                            ]
                          }
                        ]
                      }
                    ]
                    """);
                }

                if (body.Contains("gradereport_user_get_grade_items"))
                {
                    return JsonResponse("""
                    {
                      "usergrades": [
                        {
                          "courseid": 101,
                          "gradeitems": [
                            {"id": 7, "itemname": "Lab 1", "itemtype": "mod", "graderaw": 19, "grademax": 20, "lettergradeformatted": "A"}
                          ]
                        }
                      ]
                    }
                    """);
                }

                if (body.Contains("mod_assign_get_assignments"))
                {
                    return JsonResponse("""
                    {
                      "courses": [
                        {
                          "id": 101,
                          "shortname": "CS401",
                          "assignments": [
                            {"id": 88, "name": "Assignment 1", "duedate": 1800000000, "cutoffdate": 0, "intro": "<p>Build RPC</p>", "timemodified": 1700000000}
                          ]
                        }
                      ]
                    }
                    """);
                }
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new HttpClient(handler);
        var probe = new CaptivePortalNetworkProbe(client);
        var connector = new MoodleWebServicesConnector(client, probe, NullLogger<MoodleWebServicesConnector>.Instance)
        {
            AttendanceOnlyGrades = false
        };
        var ctx = new ConnectorContext("miit", "https://lms.miit.edu.mm", "CampusPulseTest/1.0", TimeSpan.FromSeconds(10));

        ConnectorHealthResult health = await connector.CheckHealthAsync(ctx);
        Assert.True(health.IsHealthy);

        AuthenticationResult auth = await connector.AuthenticateAsync(ctx, new AuthenticationCredentials("student1", "pass123"));
        Assert.True(auth.IsSuccess);
        Assert.Equal("wstoken_abc", auth.AccessToken);

        SyncManifest manifest = await connector.DiscoverChangesAsync(ctx, new SyncState(null, new Dictionary<string, string>(), new Dictionary<string, string>()));
        Assert.Single(manifest.Courses);
        Assert.Single(manifest.Sections);
        Assert.Single(manifest.Sections[0].Resources);
        Assert.Equal("Lec01.pdf", manifest.Sections[0].Resources[0].FileName);
        Assert.Single(manifest.Grades);
        Assert.Equal("19", manifest.Grades[0].Score);
        Assert.Single(manifest.Assignments);
        Assert.Equal("Build RPC", manifest.Assignments[0].Description);
    }

    [Fact]
    public async Task Connector_ReturnsFriendlyError_WhenPasswordIsWrong()
    {
        var handler = new StubHttpMessageHandler(_ =>
            JsonResponse("""{"error":"Invalid login, please try again","errorcode":"invalidlogin"}"""));

        var client = new HttpClient(handler);
        var probe = new CaptivePortalNetworkProbe(client);
        var connector = new MoodleWebServicesConnector(client, probe, NullLogger<MoodleWebServicesConnector>.Instance)
        {
            AttendanceOnlyGrades = false
        };
        var ctx = new ConnectorContext("miit", "https://lms.miit.edu.mm", "CampusPulseTest/1.0", TimeSpan.FromSeconds(10));

        AuthenticationResult auth = await connector.AuthenticateAsync(ctx, new AuthenticationCredentials("user@miit.edu.mm", "wrongpass"));

        Assert.False(auth.IsSuccess);
        Assert.Contains("Wrong username or password", auth.ErrorMessage);
    }

    [Fact]
    public async Task Connector_FiltersCoursesByNameAndRetriesTransientHttpError()
    {
        int siteInfoAttempts = 0;
        var handler = new StubHttpMessageHandler(async req =>
        {
            string body = req.Content is null ? string.Empty : await req.Content.ReadAsStringAsync();

            if (body.Contains("core_webservice_get_site_info"))
            {
                siteInfoAttempts++;
                if (siteInfoAttempts == 1)
                {
                    throw new HttpRequestException("Simulated dropped connection");
                }
                return JsonResponse("""{"userid": 42, "functions": [{"name":"core_course_get_enrolled_courses_by_timeline_classification"},{"name":"core_course_get_contents"}]}""");
            }

            if (body.Contains("core_course_get_enrolled_courses_by_timeline_classification"))
            {
                return JsonResponse("""
                {
                  "courses": [
                    {"id": 1, "shortname": "CHEM 1010 (2022-23 I Semester)", "fullname": "Chemistry"},
                    {"id": 2, "shortname": "CSE - 5017 [2026-27 I Semester]", "fullname": "Software Architecture"}
                  ]
                }
                """);
            }

            if (body.Contains("core_course_get_contents"))
            {
                return JsonResponse("[]");
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var client = new HttpClient(handler);
        var probe = new CaptivePortalNetworkProbe(client);
        var connector = new MoodleWebServicesConnector(client, probe, NullLogger<MoodleWebServicesConnector>.Instance)
        {
            CourseNameFilter = "2026-27 I Semester"
        };
        connector.UseExistingToken("tok");
        var ctx = new ConnectorContext("miit", "https://lms.miit.edu.mm", "CampusPulseTest/1.0", TimeSpan.FromSeconds(10));

        SyncManifest manifest = await connector.DiscoverChangesAsync(ctx, new SyncState(null, new Dictionary<string, string>(), new Dictionary<string, string>()));

        Assert.Equal(2, siteInfoAttempts);
        Assert.Single(manifest.Courses);
        Assert.Equal("2", manifest.Courses[0].Id);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> syncResponder)
            : this(req => Task.FromResult(syncResponder(req)))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request);
    }
}
