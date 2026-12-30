using System;
using System.Collections;
using System.Data;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.PeerToPeer;
using System.Security.Authentication;
using System.Web;
using System.Web.Configuration;
using System.Xml;
using Alphaleonis.Win32.Network;
using Newtonsoft.Json.Linq;
using static Protean.Cms;
using static Protean.stdTools;
using Protean.Tools;

namespace Protean
{

    public partial class Cms
    {

        private System.Collections.Specialized.NameValueCollection goConfig = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/web");


        public partial class Admin
        {



            #region JSON Actions

            public class JSONActions : Protean.rest.JSONActions
            {

                //public event OnErrorEventHandler OnError;

                //public delegate void OnErrorEventHandler(object sender, Tools.Errors.ErrorEventArgs e);
                private const string mcModuleName = "Cms.Admin.JSONActions";
                private System.Collections.Specialized.NameValueCollection moLmsConfig = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/lms");
                private Cms myWeb;
                private Cms.Cart myCart;
                public Cms.xForm moAdXfm;
                public Admin.AdminXforms moAdminXfm;
                public Admin.Redirects moAdminRedirect;
                public System.Collections.Specialized.NameValueCollection goConfig;
                public System.Web.HttpContext moCtx;
                public bool impersonationMode = false;



                public JSONActions(Cms.dbHelper.utils.APILog apiLog)
                {
                    //string ctest = "this constructor is being hit"; // for testing
                    myWeb = new Cms();
                    myWeb.InitializeVariables();
                    myWeb.Open();
                    myCart = new Cms.Cart(ref myWeb);
                    moAdXfm = new Cms.xForm(ref myWeb);
                    moAdminRedirect = new Admin.Redirects();
                    moAdminXfm = (Admin.AdminXforms)myWeb.getAdminXform();
                    goConfig = myWeb.moConfig;
                    moCtx = myWeb.moCtx;
                    this.apiLog = apiLog;
                }

                public void Open(XmlDocument oPageXml)
                {
                    string cProcessInfo = "";
                    try
                    {
                        moAdXfm.moPageXML = oPageXml;
                    }

                    catch (Exception ex)
                    {
                        stdTools.returnException(ref myWeb.msException, mcModuleName, "Open", ex, "", cProcessInfo, gbDebug);
                    }
                }



                public string DeleteObject(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string ObjType = "";  // Just declare at top
                    var result = default(long);
                    string ObjId = "";
                    try
                    {

                        if (this.ValidateAPICall("Administrator"))
                        {

                            if (inputJson["objType"] != null)
                            {
                                ObjType = inputJson["ObjType"].ToObject<string>();
                            }

                            if (inputJson["objId"] != null)
                            {
                                ObjId = inputJson["objId"].ToObject<string>();
                            }
                            result = myWeb.moDbHelper.DeleteObject((Cms.dbHelper.objectTypes)Convert.ToInt16(ObjType), Convert.ToInt64(ObjId), false);

                        }
                        return "[{\"Key\":\"" + ObjId + "\",\"Value\":\"" + result + "\"}]";
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "Query", ex, ""));
                        return ex.Message;
                    }
                }

                public string QueryValue(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject jObj)
                {
                    try
                    {
                        string count = "0";
                        bool bIsAuthorized = false;
                        bIsAuthorized = this.ValidateAPICall("Administrator");
                        if (bIsAuthorized)
                        {

                            object sSql = myApi.moConfig[myApi.moRequest["query"]];

                            var result = myWeb.moDbHelper.GetDataValue(Convert.ToString(sSql), CommandType.StoredProcedure);
                            count = result is null ? "" : Convert.ToString(result);

                        }
                        return "[{\"Key\":\"" + myApi.moRequest["query"] + "\",\"Value\":\"" + count + "\"}]";
                    }

                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "Query", ex, ""));
                        return ex.Message;
                    }
                }

                public string LoadUrlsForPagination(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {

                    string redirectType = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }
                    int pageloadCount = inputJson["loadCount"].ToObject<int>();
                    string JsonResult = "";
                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.LoadUrlsForPegination(ref redirectType, ref pageloadCount);
                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "LoadUrlsForPagination", ex, ""));
                        return ex.Message;
                    }

                }

                public string AddNewUrl(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string redirectType = "";
                    string oldUrl = "";
                    string newUrl = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }

                    if (inputJson["oldUrl"] != null)
                    {
                        oldUrl = inputJson["oldUrl"].ToObject<string>();
                    }

                    if (inputJson["newUrl"] != null)
                    {
                        newUrl = inputJson["newUrl"].ToObject<string>();
                    }
                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.CreateRedirect(ref redirectType, ref oldUrl, ref newUrl);
                        }

                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "AddNewUrl", ex, ""));
                        return ex.Message;
                    }

                }

                public string SearchUrl(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string redirectType = "";
                    string searchObj = "";
                    int pageloadCount = 0;

                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }
                    if (inputJson["searchObj"] != null)
                    {
                        searchObj = inputJson["searchObj"].ToObject<string>();
                    }
                    if (inputJson["loadCount"] != null)
                    {
                        pageloadCount = inputJson["loadCount"].ToObject<int>();
                    }

                    try
                    {
                        string JsonResult = "";
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.SearchUrl(ref redirectType, ref searchObj, ref pageloadCount);
                        }
                        return JsonResult;
                    }

                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "SearchUrl", ex, ""));
                        return ex.Message;
                    }

                }



                public string SaveUrls(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string redirectType = "";
                    string oldUrl = "";
                    string newUrl = "";
                    string hiddenOldUrl = "";
                    string JsonResult = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }

                    if (inputJson["oldUrl"] != null)
                    {
                        oldUrl = inputJson["oldUrl"].ToObject<string>();
                    }

                    if (inputJson["NewUrl"] != null)
                    {
                        newUrl = inputJson["NewUrl"].ToObject<string>();
                    }
                    if (inputJson["hiddenOldUrl"] != null)
                    {
                        hiddenOldUrl = inputJson["hiddenOldUrl"].ToObject<string>();
                    }

                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.CreateRedirect(ref redirectType, ref oldUrl, ref newUrl, hiddenOldUrl);
                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "SaveUrls", ex, ""));
                        return ex.Message;
                    }

                    // return JsonResult;
                }

                public string DeleteUrls(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string redirectType = "";
                    string oldUrl = "";
                    string newUrl = "";
                    string JsonResult = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }
                    if (inputJson["oldUrl"] != null)
                    {
                        oldUrl = inputJson["oldUrl"].ToObject<string>();
                    }

                    if (inputJson["NewUrl"] != null)
                    {
                        newUrl = inputJson["NewUrl"].ToObject<string>();
                    }
                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.DeleteUrls(ref redirectType, ref oldUrl, ref newUrl);
                        }

                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "DeleteUrls", ex, ""));
                        return ex.Message;
                    }
                }

                public string IsUrlPresent(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string redirectType = "";
                    string oldUrl = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }
                    if (inputJson["oldUrl"] != null)
                    {
                        oldUrl = inputJson["oldUrl"].ToObject<string>();
                    }
                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.IsUrlPresent(ref redirectType, ref oldUrl);
                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(   new Tools.Errors.ErrorEventArgs(mcModuleName, "IsUrlPresent", ex, ""));
                        return ex.Message;
                    }
                }

                public string GetTotalNumberOfUrls(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string redirectType = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }
                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.GetTotalNumberOfUrls(ref redirectType);
                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "GetTotalNumberOfUrls", ex, ""));
                        return ex.Message;
                    }
                }
                public string GetTotalNumberOfSearchUrls(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string redirectType = "";
                    string SearchObj = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }
                    if (inputJson["searchObj"] != null)
                    {
                        SearchObj = inputJson["searchObj"].ToObject<string>();
                    }

                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.GetTotalNumberOfSearchUrls(ref redirectType, ref SearchObj);
                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "GetTotalNumberOfSearchUrls", ex, ""));
                        return ex.Message;
                    }
                }

                public string LoadAllUrls(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {

                    string redirectType = "";
                    int pageloadCount = 0;
                    string actionFlag = "";
                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }
                    if (inputJson["loadCount"] != null)
                    {
                        pageloadCount = inputJson["loadCount"].ToObject<int>();
                    }
                    if (inputJson["flag"] != null)
                    {
                        actionFlag = inputJson["flag"].ToObject<string>();
                    }

                    string JsonResult = "";
                    try
                    {
                        if (myApi.mbAdminMode)
                        {

                            JsonResult = moAdminRedirect.LoadAllurls(ref redirectType, ref pageloadCount, ref actionFlag);
                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "LoadAllUrls", ex, ""));
                        return ex.Message;
                    }

                }



                public string IsParentPage(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string pageId = 0.ToString();
                    if (inputJson["pageId"] != null)
                    {
                        pageId = inputJson["pageId"].ToObject<int>().ToString();
                    }
                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            int argpageId = Convert.ToInt16(pageId);
                            JsonResult = Convert.ToString(moAdminRedirect.IsParentPage(ref argpageId));
                            pageId = argpageId.ToString();
                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "IsParentPage", ex, ""));
                        return ex.Message;
                    }
                }

                public string RedirectPage(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string redirectType = "";
                    string oldUrl = "";
                    string newUrl = "";
                    string hiddenOldUrl = "";
                    string pageId = "";
                    string isParentPage = "";
                    string sType = "";

                    if (inputJson["redirectType"] != null)
                    {
                        redirectType = inputJson["redirectType"].ToObject<string>();
                    }

                    if (inputJson["oldUrl"] != null)
                    {
                        oldUrl = inputJson["oldUrl"].ToObject<string>();
                    }

                    if (inputJson["newUrl"] != null)
                    {
                        newUrl = inputJson["newUrl"].ToObject<string>();
                    }

                    if (inputJson["pageId"] != null)
                    {
                        pageId = inputJson["pageId"].ToObject<string>();
                    }
                    if (inputJson["isParent"] != null)
                    {
                        isParentPage = inputJson["isParent"].ToObject<string>();
                    }

                    if (inputJson["pageType"] != null)
                    {
                        sType = inputJson["pageType"].ToObject<string>();
                    }

                    if (inputJson["pageurl"] != null)
                    {
                        hiddenOldUrl = inputJson["pageurl"].ToObject<string>();
                    }
                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = moAdminRedirect.RedirectPage(ref redirectType, ref oldUrl, ref newUrl, ref hiddenOldUrl, Convert.ToBoolean(isParentPage), sType, Convert.ToInt64(pageId));
                        }

                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "RedirectPage", ex, ""));
                        return ex.Message;
                    }
                }

                public string ReIndexingAPI(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string sString;
                    try
                    {
                        var objservices = new Services();

                        if (objservices.CheckUserIP())
                        {
                            bool bIsAuthorized = false;
                            bIsAuthorized = this.ValidateAPICall("Administrator");
                            if (bIsAuthorized)
                            {
                                var objAdmin = new Admin();
                                objAdmin.ReIndexing(ref myWeb);
                                sString = "success";
                            }
                            else
                            {
                                sString = "Invalid authentication";
                            }
                        }

                        else
                        {
                            sString = "No access to this IPAddress";
                        }
                        return sString;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "IsParentPage", ex, ""));
                        return ex.Message;
                    }

                }

                public string CleanfileName(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string Filename = string.Empty;
                    var fsHelper = new Protean.fsHelper();

                    try
                    {
                        if (myApi.mbAdminMode)
                        {

                            if (myApi.moRequest.QueryString["Filename"] != null)
                            {
                                Filename = myApi.moRequest.QueryString["Filename"];
                            }
                            if (!string.IsNullOrEmpty(Filename))
                            {
                                JsonResult = fsHelper.CleanfileName(Filename);
                            }

                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "ReplaceRegularExpression", ex, ""));
                        return ex.Message;
                    }
                }
                public string GetExistsFileName(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject jObj)
                {
                    try
                    {
                        return Convert.ToString(moCtx.Session["ExistsFileName"]);
                    }
                    catch
                    {
                    }
                    finally
                    {
                        moCtx.Session["ExistsFileName"] = null;
                    }

                    return default;
                }
                public string CompressImage(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "0";
                    string Filename = string.Empty;
                    var fsHelper = new Protean.fsHelper();
                    string TinyAPIKey = goConfig["TinifyKey"];
                    try
                    {
                        if (myApi.mbAdminMode)
                        {

                            if (myApi.moRequest.QueryString["Filename"] != null)
                            {
                                var oImgTool = new Tools.Image("");
                                oImgTool.TinifyKey = TinyAPIKey;
                                var oFile = new System.IO.FileInfo(myApi.goServer.MapPath(myApi.moRequest.QueryString["Filename"]));
                                JsonResult = "reduction:'" + oImgTool.CompressImage(oFile, true) / 1000d + "'";
                                oFile.Refresh();
                                JsonResult = JsonResult + ",new_size:'" + oFile.Length / 1000d + "'";
                            }

                        }
                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "ReplaceRegularExpression", ex, ""));
                        return ex.Message;
                    }
                }
                public string SendReviewCompleteEmail(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string ReviewId = string.Empty;
                    var fsHelper = new Protean.fsHelper();

                    try
                    {
                        if (inputJson != null)
                        {
                            if (inputJson["ReviewId"].ToString() != null)
                            {
                                ReviewId = inputJson["ReviewId"].ToString();
                            }
                        }
                        else
                        {
                            ReviewId = myWeb.moRequest["id"];
                        }
                        // Send Email
                        var oMsg = new Protean.Messaging();
                        XmlDocument doc = new XmlDocument();
                        string strUrl = "https://www.intotheblue.co.uk";
                        string CustomerName = string.Empty;
                        string strEmail = "";
                        System.Collections.Specialized.NameValueCollection moMailConfig = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/mailinglist");
                        string xsltPath = moMailConfig["ReviewCompleteEmailTemplatePath"];

                        var dtReviewerEmail = new DataTable();
                        Hashtable arrParms = new Hashtable();
                        arrParms.Add("ReviewId", ReviewId);
                        using (var oDr = myWeb.moDbHelper.getDataReaderDisposable("spSendEmailAfterSubmitReview", CommandType.StoredProcedure, (Hashtable)arrParms))
                        {
                            if (oDr != null)
                            {
                                while (oDr.Read())
                                {
                                    XmlNode ReviewContentXML = (XmlNode)doc.CreateElement("ReviewContentXML");
                                    string cContentXmlDetail = Convert.ToString(oDr["cContentXmlDetail"]);
                                    if (!string.IsNullOrEmpty(cContentXmlDetail))
                                    {
                                        ReviewContentXML.InnerXml = cContentXmlDetail;
                                        CustomerName = Convert.ToString(ReviewContentXML.SelectSingleNode("Content/Reviewer/node()").Value);

                                        if (ReviewContentXML.SelectSingleNode("Content/ReviewerEmail/node()") != null)
                                        {
                                            strEmail = Convert.ToString(ReviewContentXML.SelectSingleNode("Content/ReviewerEmail/node()").Value);
                                            XmlElement xmlDetails = (XmlElement)doc.CreateElement("Order");
                                            xmlDetails.InnerXml = "<strUrl>" + strUrl + "</strUrl>";
                                            xmlDetails.InnerXml = xmlDetails.InnerXml + "<CustomerName>" + CustomerName + "</CustomerName>";
                                            // Send Email
                                            Cms.dbHelper argodbHelper = null;
                                            oMsg.emailer(xmlDetails, xsltPath, "INTOTHEBLUE experience completion", moMailConfig["FromEmail"], strEmail, "Thank you", odbHelper: ref argodbHelper);
                                        }
                                    }
                                }
                            }
                        }

                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "ReplaceRegularExpression", ex, ""));
                        return ex.Message;
                    }
                }

                public string SaveMultipleLibraryImages(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    string JsonResult = "";
                    string nContentId = "";
                    string cRelatedLibraryImages = "";
                    string cSkipAttribute = "false";
                    int count = moCtx.Request.Files.Count;

                    if (moCtx.Request["contentId"] != null)
                    {
                        nContentId = moCtx.Request["contentId"];
                    }

                    if (moCtx.Request["cRelatedLibraryImages"] != null)
                    {
                        cRelatedLibraryImages = moCtx.Request["cRelatedLibraryImages"];
                    }

                    try
                    {
                        if (myApi.mbAdminMode)
                        {
                            JsonResult = myWeb.moDbHelper.CreateLibraryImages(Convert.ToInt16(nContentId), cRelatedLibraryImages, cSkipAttribute, "LibraryImage");
                        }

                        return JsonResult;
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "RedirectPage", ex, ""));
                        return ex.Message;
                    }
                }
                public string RunPowershellOperations(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
                    System.Collections.Specialized.NameValueCollection moConfig = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/web");

                    string cPS1FileName = "";
                    string result = "";
                    string powershellFilePath = "";

                    
                    Tools.Security.Impersonate oImp = null;
                    oImp = new Tools.Security.Impersonate();

                    bool impersonationMode = false;
                    if (!string.IsNullOrEmpty(goConfig["AdminAcct"]) && goConfig["AdminGroup"] != "AzureWebApp")
                    {
                        impersonationMode = true;
                    }

                    try
                    {
                        if (impersonationMode)
                        {
                            if (myApi.mbAdminMode)
                            {
                                if (inputJson != null)
                                {
                                    if (inputJson["PS1FilePath"] != null && !string.IsNullOrEmpty(inputJson["PS1FilePath"].ToString()))
                                    {
                                        cPS1FileName = inputJson["PS1FilePath"].ToString();

                                        if (!string.IsNullOrEmpty(goConfig["PS1FilePath"]))
                                        {
                                            powershellFilePath = goConfig["PS1FilePath"];
                                        }
                                        PowerShellHelper powershellHelper = new PowerShellHelper(powershellFilePath);
                                        if (File.Exists(powershellFilePath + cPS1FileName))
                                        {
                                            result = powershellHelper.GitCommandExecution(cPS1FileName);
                                           
                                        }
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        result = $"Error during Git operation: {ex.Message}";
                    }

                    return result;
                }

                public string GetUser(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    try
                    {
                        var result = new JObject();
                        long userId;
                        if (myApi.mbAdminMode && long.TryParse(Convert.ToString(inputJson?["userId"]), out userId) && userId > 0L)
                        {
                            string sSql = "SELECT u.nDirKey, u.cDirName, u.cDirEmail, u.cDirXml, a.nStatus FROM tblDirectory u " +
                                "LEFT OUTER JOIN tblAudit a ON u.nAuditId = a.nAuditKey " +
                                "WHERE u.cDirSchema = 'User' AND u.nDirKey = " + userId;
                            using (var oDr = myWeb.moDbHelper.getDataReaderDisposable(sSql))
                            {
                                if (oDr.Read())
                                {
                                    result = UserToJson(oDr);
                                }
                            }
                        }
                        return Newtonsoft.Json.JsonConvert.SerializeObject(result);
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "GetUser", ex, ""));
                        return ex.Message;
                    }
                }

                public string SearchUsers(ref Protean.rest myApi, ref Newtonsoft.Json.Linq.JObject inputJson)
                {
                    const int maxResults = 25;
                    try
                    {
                        var users = new JArray();
                        bool truncated = false;
                        string search = Convert.ToString(inputJson?["search"]).Trim();

                        if (myApi.mbAdminMode && search.Length >= 2)
                        {
                            string[] terms = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            string sSql = "SELECT u.nDirKey, u.cDirName, u.cDirEmail, u.cDirXml, a.nStatus FROM tblDirectory u " +
                                "LEFT OUTER JOIN tblAudit a ON u.nAuditId = a.nAuditKey " +
                                "WHERE u.cDirSchema = 'User'";
                            foreach (string term in terms)
                            {
                                string like = term.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]").Replace("'", "''");
                                sSql += $" AND (u.cDirName LIKE N'%{like}%' OR u.cDirEmail LIKE N'%{like}%' OR u.cDirXml LIKE N'%{like}%')";
                            }
                            sSql += " ORDER BY u.cDirName";

                            using (var oDr = myWeb.moDbHelper.getDataReaderDisposable(sSql))
                            {
                                while (oDr.Read())
                                {
                                    JObject user = UserToJson(oDr);
                                    // cDirXml LIKE also matches tag names, so check the actual values
                                    string values = $"{user["username"]} {user["name"]} {user["email"]}";
                                    if (Array.TrueForAll(terms, t => values.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0))
                                    {
                                        if (users.Count == maxResults)
                                        {
                                            truncated = true;
                                            break;
                                        }
                                        users.Add(user);
                                    }
                                }
                            }
                        }
                        return Newtonsoft.Json.JsonConvert.SerializeObject(new JObject(new JProperty("users", users), new JProperty("truncated", truncated)));
                    }
                    catch (Exception ex)
                    {
                        RaiseOnError(new Tools.Errors.ErrorEventArgs(mcModuleName, "SearchUsers", ex, ""));
                        return ex.Message;
                    }
                }

                private static JObject UserToJson(IDataRecord record)
                {
                    string username = Convert.ToString(record["cDirName"]);
                    string email = Convert.ToString(record["cDirEmail"]);
                    string name = "";
                    try
                    {
                        var userXml = new XmlDocument();
                        userXml.LoadXml(Convert.ToString(record["cDirXml"]));
                        name = $"{userXml.SelectSingleNode("User/FirstName")?.InnerText} {userXml.SelectSingleNode("User/LastName")?.InnerText}".Trim();
                        if (string.IsNullOrEmpty(email))
                        {
                            email = userXml.SelectSingleNode("User/Email")?.InnerText ?? "";
                        }
                    }
                    catch (XmlException)
                    {
                        // users with missing or malformed XML are still listed by username
                    }

                    string status = Convert.ToString(record["nStatus"]);
                    return new JObject(
                        new JProperty("id", Convert.ToInt64(record["nDirKey"])),
                        new JProperty("username", username),
                        new JProperty("name", name),
                        new JProperty("email", email),
                        new JProperty("active", status != "0"));
                }

            }
            #endregion

        }

    }
}