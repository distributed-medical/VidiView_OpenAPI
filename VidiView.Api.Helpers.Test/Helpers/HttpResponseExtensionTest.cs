using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using VidiView.Api.DataModel;
using VidiView.Api.Exceptions;

namespace VidiView.Api.Helpers.Test.Helpers;

[TestClass]
public class HttpResponseExtensionTest
{
    [TestMethod]
    public async Task DeserializeHtmlThrows()
    {
        const string html = "<!doctype html><html><body>Not JSON</body></html>";
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html")
        };

        try
        {
            await response.DeserializeAsync<Study>();
            Assert.Fail("Expected exception");
        }
        catch (E1039_DeserializeException ex)
        {
            Assert.AreEqual(html, ex.RawResponse);
        }
    }
}
