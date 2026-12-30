using BundleTransformer.Core.Builders;
using BundleTransformer.Core.Bundles;
using BundleTransformer.Core.Orderers;
using BundleTransformer.Core.Transformers;
using Microsoft.Ajax.Utilities;
using Newtonsoft.Json.Linq;
using Protean.Handlers;
using Protean.Tools;
using SkiaSharp;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Data.SqlTypes;
//using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Configuration;
using System.Web.Optimization;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.XPath;
using static Protean.stdTools;
using static Protean.Tools.Xml;
using static System.Globalization.CultureInfo;

namespace Protean
{
    public static partial class xmlTools
    {

        public class xsltExtensions
        {

            #region Declarations

            private Cms myWeb;
            // For saving object, dont want to keep chewing processing power during a transform
            public Hashtable oSaveHash;

            // 'for anything controlling web
            // Public Event OnError(ByVal sender As Object, ByVal e As Protean.Tools.Errors.ErrorEventArgs)

            // Protected Overridable Sub OnComponentError(ByVal sender As Object, ByVal e As Protean.Tools.Errors.ErrorEventArgs) ' Handles Me.OnError
            // 'deals with the error ' ALWAYS IN DEBUG MODE HERE !!!
            // returnException(e.ModuleName, e.ProcedureName, e.Exception, myWeb.mcEwSiteXsl, e.AddtionalInformation, True)
            // 'close connection pooling
            // If Not myWeb.moDbHelper Is Nothing Then
            // Try
            // myWeb.moDbHelper.CloseConnection()
            // Catch ex As Exception

            // End Try
            // End If
            // 'then raises a public event
            // RaiseEvent OnError(sender, e)
            // End Sub

            public string awaitingImgPath = "/ewcommon/images/img-missing.png";

            // Cached config values for image processing to avoid repeated dictionary lookups
            private bool? _isDebugMode;
            private string _tinifyKey;
            private short? _webPQuality;
            private string _forceImageResize;
            private string _projectPath;
            private int? _jpegQuality;

            // Thread-safe Random instance to avoid creating new Random() on every call
            // which causes non-random results when called in quick succession
            private static readonly System.Threading.ThreadLocal<Random> _random = 
                new System.Threading.ThreadLocal<Random>(() => new Random(Guid.NewGuid().GetHashCode()));

            #endregion

            #region Initialisation/Private
            public xsltExtensions(ref Cms aWeb)
            {
                myWeb = aWeb;
                if (myWeb.bs5)
                    awaitingImgPath = "/ptn/core/images/img-missing.png";

            }

            public xsltExtensions()
            {
                myWeb = null;
            }

            /// <summary>
            /// Gets a configuration section with caching to avoid repeated WebConfigurationManager calls.
            /// Uses SaveObject/GetObject cache for non-web sections.
            /// </summary>
            private System.Collections.Specialized.NameValueCollection GetConfigSection(string sectionName)
            {
                // For "web" section, use myWeb.moConfig if available
                if (sectionName.Equals("web", StringComparison.OrdinalIgnoreCase) && myWeb?.moConfig != null)
                {
                    return myWeb.moConfig;
                }

                // Check cache first
                string cacheKey = "Config_" + sectionName;
                var cached = GetObject(cacheKey) as System.Collections.Specialized.NameValueCollection;
                if (cached != null)
                {
                    return cached;
                }

                // Load and cache the section
                var config = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/" + sectionName);
                if (config != null)
                {
                    SaveObject(cacheKey, config);
                }
                return config;
            }

            /// <summary>
            /// Cached property for Debug mode to avoid repeated dictionary lookups in error handlers.
            /// </summary>
            private bool IsDebugMode
            {
                get
                {
                    if (!_isDebugMode.HasValue && myWeb?.moConfig != null)
                    {
                        _isDebugMode = myWeb.moConfig["Debug"]?.ToLower() == "on";
                    }
                    return _isDebugMode ?? false;
                }
            }

            /// <summary>
            /// Cached property for TinifyKey to avoid repeated dictionary lookups during image compression.
            /// </summary>
            private string TinifyKey
            {
                get
                {
                    if (_tinifyKey == null && myWeb?.moConfig != null)
                    {
                        _tinifyKey = myWeb.moConfig["TinifyKey"];
                    }
                    return _tinifyKey;
                }
            }

            /// <summary>
            /// Cached property for WebP quality to avoid repeated dictionary lookups.
            /// </summary>
            private short WebPQuality
            {
                get
                {
                    if (!_webPQuality.HasValue && myWeb?.moConfig != null)
                    {
                        if (myWeb.moConfig["WebPQuality"] != null)
                        {
                            _webPQuality = Convert.ToInt16(myWeb.moConfig["WebPQuality"]);
                        }
                        else
                        {
                            _webPQuality = 60; // Default value
                        }
                    }
                    return _webPQuality ?? 60;
                }
            }

            /// <summary>
            /// Cached property for ForceImageResize setting to avoid repeated dictionary lookups.
            /// Supports three modes:
            /// - "false" or empty: Smart regeneration (only if source newer than target)
            /// - "true": Create if missing, skip if exists (fast dev mode)
            /// - "hard": Always regenerate (slow but ensures fresh images)
            /// </summary>
            private string ForceImageResizeMode
            {
                get
                {
                    if (_forceImageResize == null && myWeb?.moConfig != null)
                    {
                        string configValue = myWeb.moConfig["ForceImageResize"]?.ToLower();
                        _forceImageResize = string.IsNullOrEmpty(configValue) ? "false" : configValue;
                    }
                    return _forceImageResize ?? "false";
                }
            }

            /// <summary>
            /// Cached property for ProjectPath to avoid repeated dictionary lookups during bundle operations.
            /// Accessed 10+ times per BundleJS/BundleCSS call.
            /// </summary>
            private string ProjectPath
            {
                get
                {
                    if (_projectPath == null && myWeb?.moConfig != null)
                    {
                        _projectPath = myWeb.moConfig["ProjectPath"] ?? string.Empty;
                    }
                    return _projectPath ?? string.Empty;
                }
            }

            /// <summary>
            /// Cached property for JpegQuality to avoid repeated dictionary lookups during image resize.
            /// </summary>
            private int JpegQuality
            {
                get
                {
                    if (!_jpegQuality.HasValue && myWeb?.moConfig != null)
                    {
                        if (!string.IsNullOrEmpty(myWeb.moConfig["JpegQuality"]))
                        {
                            _jpegQuality = Convert.ToInt32(myWeb.moConfig["JpegQuality"]);
                        }
                        else
                        {
                            _jpegQuality = 99; // Default value
                        }
                    }
                    return _jpegQuality ?? 99;
                }
            }
            #endregion


            private static class CompiledRegex
            {
                public static readonly Regex XmlDeclaration = new Regex(
                    @"<\?xml.*?\?>",
                    RegexOptions.IgnoreCase | RegexOptions.Compiled);

                public static readonly Regex XmlNamespace = new Regex(
                    @"<\?xml:namespace[^>]*\?>",
                    RegexOptions.IgnoreCase | RegexOptions.Compiled);

                // Culture identifier regex for formatdate method
                // Avoids creating new Regex instance on every formatdate call with culture parameter
                public static readonly Regex CultureIdentifier = new Regex(
                    @"^([a-z]{2})(-([a-z]{2,3}))?$",
                    RegexOptions.IgnoreCase | RegexOptions.Compiled);
            }

            #region XSLT Functions

            private void SaveObject(string Name, object Item)
            {
                try
                {
                    if (oSaveHash is null)
                        oSaveHash = new Hashtable();
                    if (oSaveHash.Contains(Name))
                    {
                        oSaveHash[Name] = Item;
                    }
                    else
                    {
                        oSaveHash.Add(Name, Item);
                    }
                }
                catch (Exception)
                {
                    // Do Nothing
                }
            }

            private object GetObject(string Name)
            {
                if (oSaveHash != null)
                {
                    if (oSaveHash.Contains(Name))
                    {
                        return oSaveHash[Name];
                    }
                    else
                    {
                        return null;
                    }
                }
                else
                {
                    return null;
                }
            }


            public XmlElement GetContentInstance(string cXformName, string cModuleType)
            {

                var oXfrm = new xForm(ref myWeb.msException);

                if (!string.IsNullOrEmpty(cModuleType))
                    cXformName = cXformName + "/" + cModuleType;

                // Fix: Array.Append returns a new array, doesn't modify in place
                // Create array with both folders directly
                string[] commonfolders = new string[] { "", "/ewcommon" };

                oXfrm.load("/xforms/content/" + cXformName + ".xml", commonfolders);

                return oXfrm.Instance;

            }

            public int stringcompare(string stringX, string stringY)
            {
                // Case-insensitive compare
                int cmp = string.Compare(stringX, stringY, StringComparison.OrdinalIgnoreCase);
                if (cmp < 0) return -1;
                if (cmp > 0) return 1;
                return 0;

            }




            public bool RegexTest(string input, string pattern)
            {

                bool result = false;


                if (!(string.IsNullOrEmpty(pattern) | string.IsNullOrEmpty(input)))
                {

                    try
                    {
                        result = Regex.IsMatch(input, pattern, RegexOptions.IgnoreCase);
                    }
                    catch (Exception)
                    {
                        // Do nothing - jsut here is case the input or pattern are crap
                    }

                }

                return result;

            }


            public string RegexResult(string input, string pattern, string resultIndex)
            {
                try
                {
                    if (input == "")
                    {

                        return "";
                    }
                    else
                    {
                        string[] results;
                        if (resultIndex == "")
                        {
                            resultIndex = "0";
                        }

                        if (!(string.IsNullOrEmpty(pattern) | string.IsNullOrEmpty(input)))
                        {
                            try
                            {
                                results = Regex.Split(input, pattern);
                                return results[Convert.ToInt16(resultIndex)];
                            }
                            catch (Exception ex)
                            {
                                return ex.Message;
                            }
                        }
                        else
                        {
                            return "input or pattern not defined";
                        }
                    }
                }
                catch {
                    return "";
                }
            }



            public string ToTitleCase(string input)
            {

                return CurrentCulture.TextInfo.ToTitleCase(input);

            }

            public string Trim(string input)
            {

                return input.Trim();

            }

            public string TruncateString(string input, long limit)
            {

                return Tools.Text.TruncateString(input, limit);

            }

            public string replacestring(string text, string replace, string replaceWith)
            {
                try
                {
                    if (!string.IsNullOrEmpty(text) & !string.IsNullOrEmpty(replace))
                    {
                        return text.Replace(replace, replaceWith);
                    }
                    else
                    {
                        return text;
                    }
                }
                catch (Exception)
                {
                    return text;
                }
            }

            public string escapeJs(string text)
            {
                try
                {
                    return Tools.Text.EscapeJS(text);
                }
                catch (Exception)
                {
                    return text;
                }
            }

            public string escapeJson(string text)
            {
                try
                {

                    string orig = text;
                    if (!string.IsNullOrEmpty(text))
                    {
                        text = text.Replace(@"\", @"\\");
                        text = text.Replace("/", @"\/");
                        text = text.Replace("&#8;", @"\b");
                        text = text.Replace("&#13;", @"\r");
                        text = text.Replace("&#10;", @"\n");
                        text = text.Replace("#9;", @"\t");
                        text = text.Replace("\"", @"\""");
                    }
                    if ((orig ?? "") != (text ?? ""))
                    {
                        return text;
                    }
                    else
                    {
                        return orig;
                    }
                }
                catch (Exception)
                {
                    return text;
                }
            }

            public object escapeJsHTML(XmlNode oContextNode)
            {
                string Text = "";
                try
                {

                    Text = Convert.ToString(oContextNode.OuterXml);

                    string orig = Text;
                    if (!string.IsNullOrEmpty(Text))
                    {
                        Text = Text.Replace("xmlns=\"http://www.w3.org/1999/xhtml\"", "");
                        Text = Text.Replace(@"\", @"\\");
                        Text = Text.Replace("&#13;", "\r");
                        Text = Text.Replace("&#10;", "\n");
                        Text = Text.Replace("#9;", "\t");
                        Text = Text.Replace("'", "\\'");
                        Text = Text.Replace("’", "\\'");
                        Text = Text.Replace("\r\n", "").Replace("\n", "").Replace("\r", "");
                    }
                    if ((orig ?? "") != (Text ?? ""))
                    {
                        var oXML = new XmlDocument();
                        oXML.AppendChild(oXML.CreateElement("div"));
                        oXML.DocumentElement.InnerXml = Text;
                        return oXML.DocumentElement;
                    }
                    else
                    {
                        return orig;
                    }
                }
                catch (Exception)
                {
                    return Text;
                }
            }

            public string safeURL(string text)
            {
                try
                {
                    string orig = text;
                    text = HttpUtility.UrlEncode(text);
                    if ((orig ?? "") != (text ?? ""))
                    {
                        return text;
                    }
                    else
                    {
                        return orig;
                    }
                }
                catch (Exception)
                {
                    return text;
                }
            }

            public string cleantitle(string text)
            {
                try
                {
                    return "<span>" + text.Replace("&lt;", "<") + "</span>";
                }
                catch (Exception)
                {
                    return text;
                }
            }

            public int randomnumber(int min, int max)
            {
                try
                {
                    return _random.Value.Next(min, max);
                }
                catch (Exception)
                {
                    return min;
                }
            }

            public string randomseries(int min, int max, int count)
            {
                try
                {
                    var list = new List<int>();
                    var rand = _random.Value;

                    if (max - min < count)
                    {
                        count = max - min;
                    }

                    while (count != 0)
                    {
                        int newNo = rand.Next(min, max);
                        if (!list.Contains(newNo))
                        {
                            list.Add(newNo);
                            count = count - 1;
                        }
                    }

                    string returnStr = string.Empty;
                    int i;
                    var loopTo = list.Count - 1;
                    for (i = 0; i <= loopTo; i++)
                        returnStr = returnStr + list[i].ToString() + ",";
                    return returnStr.TrimEnd(',');
                }

                catch (Exception)
                {
                    return min.ToString();
                }
            }

            public string getGUID()
            {
                try
                {
                    return Guid.NewGuid().ToString();
                }
                catch (Exception)
                {
                    return "noguid";
                }
            }

            public string cleanname(string name)
            {
                try
                {
                    return Tools.Text.CleanName(name, false, true);
                }
                catch (Exception)
                {
                    return "error";
                }
            }


            public string getdate(string dateString)
            {
                try
                {
                    switch (dateString ?? "")
                    {
                        case "now()":
                        case "Now()":
                        case "now":
                        case "Now":
                            {
                                dateString = XmlDate(DateTime.Now, true);
                                break;
                            }
                    }
                    return dateString;
                }
                catch (Exception)
                {
                    return dateString;
                }
            }


            public string dateadd(string dateString, long Interval, string IntervalType)
            {
                try
                {
                    if (Tools.Text.IsDate(dateString))
                    {
                        switch (IntervalType ?? "")
                        {
                            case "h":
                            case "H":
                            case "Hour":
                            case "hour":
                            case "HOUR":
                                {
                                    dateString = Convert.ToString(Convert.ToDateTime(dateString).AddHours(Interval));
                                    break;
                                }
                            case "d":
                            case "D":
                            case "Day":
                            case "day":
                            case "DAY":
                                {
                                    dateString = Convert.ToString(Convert.ToDateTime(dateString).AddDays(Interval));
                                    break;
                                }
                            case "m":
                            case "M":
                            case "Month":
                            case "month":
                            case "MONTH":
                                {
                                    dateString = Convert.ToString(Convert.ToDateTime(dateString).AddMonths((int)Interval));
                                    break;
                                }
                            case "y":
                            case "Y":
                            case "Year":
                            case "year":
                            case "YEAR":
                                {
                                    dateString = Convert.ToString(Convert.ToDateTime(dateString).AddYears((int)Interval));
                                    break;
                                }
                        }

                    }
                    return XmlDate(dateString, false);
                }
                catch (Exception)
                {
                    return dateString;
                }
            }

            public string formatdate(string dateString, string dateFormat)
            {
                try
                {
                    if (Tools.Text.IsDate(dateString))
                    {
                        dateString = Convert.ToDateTime(dateString).ToString(dateFormat);
                    }
                    return dateString;
                }
                catch (Exception)
                {
                    return dateString;
                }
            }

            public string formatdate(string dateString, string dateFormat, string cultureIdentifier)
            {
                try
                {
                    if (Tools.Text.IsDate(dateString))
                    {
                        CultureInfo culture;
                        // Try to work out the culture.
                        if (string.IsNullOrEmpty(cultureIdentifier))
                        {
                            culture = CurrentCulture;
                        }
                        else
                        {
                            // Use compiled regex instead of creating new instance each call
                            var cultureParams = CompiledRegex.CultureIdentifier.Match(cultureIdentifier);
                            if (cultureParams.Groups.Count == 4)
                            {
                                string language = cultureParams.Groups[1].Value;
                                string country = cultureParams.Groups[3].Value;
                                if (string.IsNullOrEmpty(country))
                                    country = language;
                                culture = new CultureInfo(language.ToLower() + "-" + country.ToUpper());
                            }
                            else
                            {
                                culture = CurrentCulture;
                            }
                        }

                        dateString = Convert.ToDateTime(dateString).ToString(dateFormat, culture.DateTimeFormat);
                    }
                    return dateString;
                }
                catch (Exception)
                {
                    return dateString;
                }
            }

            public string datediff(string date1String, string date2String, string datePart)
            {
                string nDiff = "";
                try
                {
                    nDiff = Tools.Text.DateDiff( date1String, date2String, datePart).ToString();
                    return nDiff;
                }
                catch (Exception)
                {
                    return nDiff;
                }
            }

            public string datedaylightsaving(string sInput)
            {
                // returns the date with the offset if it's in daylight saving
                string sReturn;
                DateTime dteWorking;

                try
                {
                    dteWorking = Convert.ToDateTime(sInput);
                    if (dteWorking.IsDaylightSavingTime() == true)
                    {
                        dateadd("H", 1L, Convert.ToString(dteWorking));
                        sReturn = formatDateISO8601(dteWorking) + "+01:00";
                    }
                    else
                    {
                        sReturn = sInput;
                    }
                }
                catch (Exception)
                {
                    sReturn = sInput;
                }
                return sReturn;
            }

            private string formatDateISO8601(DateTime dteIn)
            {
                try
                {
                    var strResult = new System.Text.StringBuilder();
                    strResult.Append(dteIn.Year);
                    strResult.Append("-");
                    strResult.Append(normaliseTwoCharacters(dteIn.Month.ToString()));
                    strResult.Append("-");
                    strResult.Append(normaliseTwoCharacters(dteIn.Day.ToString()));
                    strResult.Append("T");
                    strResult.Append(normaliseTwoCharacters(dteIn.Hour.ToString()));
                    strResult.Append(":");
                    strResult.Append(normaliseTwoCharacters(dteIn.Minute.ToString()));
                    strResult.Append(":");
                    strResult.Append(normaliseTwoCharacters(dteIn.Second.ToString()));
                    return strResult.ToString();
                }
                catch (Exception)
                {
                    return dteIn.ToString();
                }
            }

            private string normaliseTwoCharacters(string strIn)
            {
                try
                {
                    switch (strIn.Length)
                    {
                        case var @case when @case > 1:
                            {
                                return strIn;
                            }
                        case var case1 when case1 == 1:
                            {
                                return "0" + strIn;
                            }

                        default:
                            {
                                return "00";
                            }
                    }
                }
                catch (Exception)
                {
                    return "00";
                }
            }

            public string textafterlast(string text, string search)
            {
                try
                {
                    if (text.LastIndexOf(search) > 0)
                    {
                        text = text.Substring(text.LastIndexOf(search) + search.Length);
                    }
                    return text;
                }
                catch (Exception)
                {
                    return text;
                }
            }

            public string SubscriptionPrice(string nPrice, string cPriceUnit, int nDuration, string cDurationUnit)
            {

                // Gets the price of the subscription
                try
                {
                    DateTime dFinish;
                    switch (cDurationUnit ?? "")
                    {
                        case "Day":
                            {
                                dFinish = DateTime.Now.AddDays(nDuration);
                                break;
                            }
                        case "Week":
                            {
                                dFinish = DateTime.Now.AddDays(nDuration * 7);
                                break;
                            }
                        case "Month":
                            {
                                dFinish = DateTime.Now.AddMonths(nDuration);
                                break;
                            }
                        case "Year":
                            {
                                dFinish = DateTime.Now.AddYears(nDuration);
                                break;
                            }

                        default:
                            {
                                dFinish = DateTime.Now;
                                break;
                            }
                    }

                    double nEndPrice = 0d;
                    switch (cPriceUnit ?? "")
                    {
                        case "Day":
                            {
                                nEndPrice = (int)Math.Round(dFinish.Subtract(DateTime.Now).TotalDays) * Convert.ToDouble(nPrice);
                                break;
                            }
                        case "Week":
                            {
                                nEndPrice = (double)RoundUp(dFinish.Subtract(DateTime.Now).TotalDays / 7d, 0, 0) * Convert.ToDouble(nPrice);
                                break;
                            }
                        case "Month":
                            {
                                // this will be trickier
                                // need to step through each month
                                var dCurrent = DateTime.Now;
                                int nMonths = 0;
                                while (dCurrent < dFinish)
                                {
                                    dCurrent = dCurrent.AddMonths(1);
                                    nMonths += 1;
                                }
                                nEndPrice = nMonths * Convert.ToDouble(nPrice);
                                break;
                            }
                        case "Year":
                            {
                                // same as months
                                var dCurrent = DateTime.Now;
                                int nYears = 0;
                                while (dCurrent < dFinish)
                                {
                                    dCurrent = dCurrent.AddYears(1);
                                    nYears += 1;
                                }
                                nEndPrice = nYears * Convert.ToDouble(nPrice);
                                break;
                            }

                        default:
                            {
                                nEndPrice = 0d;
                                break;
                            }
                    }
                    return nEndPrice.ToString();
                }
                catch (Exception)
                {
                    return 0.ToString();
                }
            }

            public string CleanHTML(string cHTMLString)
            {
                try
                {
                    string cTheString = cHTMLString.Replace("&gt;", ">").Replace("&lt;", "<");
                    cTheString = convertEntitiesToCodes(cTheString);
                    cTheString = stdTools.tidyXhtmlFrag(cTheString, true);
                    return cTheString;
                }
                catch (Exception)
                {
                    return cHTMLString;
                }
            }

            public object CleanHTMLNode(XPathNodeIterator oHtmlNode, string RemoveTags)
            {

                var oXML = new XmlDocument();
                string cHtml;
                string cHtmlOut;
                try
                {
                    if (oHtmlNode is null | string.IsNullOrEmpty(oHtmlNode.Current.InnerXml.Trim()))
                    {
                        cHtml = "";
                        return cHtml;
                    }
                    else
                    {
                        cHtml = oHtmlNode.Current.InnerXml;

                        cHtml = cHtml.Replace( "&amp;", "&");

                        cHtml = convertEntitiesToCodes(cHtml);
                        cHtml = convertStringToEntityCodes(cHtml);

                        cHtml = cHtml.Replace("&gt;", ">").Replace("&lt;", "<");
                        cHtml = cHtml.Replace("&amp;#", "&#");
                        cHtml = $"<div>{cHtml}</div>";
                        if (cHtml.Contains("<?xml"))
                        {
                            cHtml = CompiledRegex.XmlDeclaration.Replace(cHtml, "");
                            cHtml = CompiledRegex.XmlNamespace.Replace(cHtml, "");
                        }

                        cHtmlOut = stdTools.tidyXhtmlFrag(cHtml, true, true, RemoveTags);

                        cHtmlOut = cHtmlOut.Replace("&#x0;", "");
                        cHtmlOut = cHtmlOut.Replace(" &#0;", "");

                        if (string.IsNullOrEmpty(cHtmlOut) | string.IsNullOrEmpty(cHtmlOut))
                        {
                            return null;
                        }
                        else
                        {
                            try
                            {
                                cHtmlOut = cHtmlOut.Replace("&amp;#", "&#");
                                oXML.LoadXml(cHtmlOut);
                                return oXML.DocumentElement;
                            }
                            catch (Exception)
                            {
                                // Lets try option 2 first before we raise an error
                                // RaiseEvent XSLTError(ex.ToString)
                                try
                                {
                                    oXML = new XmlDocument();
                                    oXML.AppendChild(oXML.CreateElement("div"));
                                    oXML.DocumentElement.InnerXml = cHtmlOut;
                                    return oXML.DocumentElement;
                                }
                                catch (Exception)
                                {
                                    return cHtmlOut;
                                }
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    cHtml = "";
                    return cHtml;
                }
            }

            public object CleanHTMLElement(XPathNodeIterator oContextNode, string RemoveTags)
            {

                var oXML = new XmlDocument();
                string cHtml;
                string cHtmlOut;
                string cError;

                if (oContextNode is null)
                {
                    cHtml = "";
                    return cHtml;
                }
                else
                {
                    oContextNode.MoveNext();

                    cHtml = Convert.ToString(oContextNode.Current.InnerXml);
                    cHtml = convertStringToEntityCodes(cHtml);
                    cHtml = convertEntitiesToCodesFast(cHtml);
                    cHtml = cHtml.Replace( "&gt;", ">").Replace("&lt;", "<");
                    cHtml = "<div>" + cHtml + "</div>";



                    cHtmlOut = stdTools.tidyXhtmlFrag(cHtml, true, true, RemoveTags);

                    cHtmlOut = cHtmlOut.Replace("&#x0;", "");
                    cHtmlOut = cHtmlOut.Replace(" &#0;", "");

                    cHtmlOut = convertEntitiesToCodesFast(cHtmlOut);

                    if (string.IsNullOrEmpty(cHtmlOut) | string.IsNullOrEmpty(cHtmlOut) | (cHtmlOut ?? "") == Environment.NewLine)
                    {
                        return "";
                    }
                    else
                    {
                        try
                        {
                            // Return cHtmlOut
                            cHtmlOut = cHtmlOut.Replace("&amp;#", "&#");
                            oXML.LoadXml(cHtmlOut);
                            return oXML.DocumentElement;
                        }
                        catch (Exception ex)
                        {
                            // Lets try option 2 first before we raise an error
                            // RaiseEvent XSLTError(ex.ToString)
                            try
                            {
                                cError = ex.Message; //for breakpoint
                                oXML = new XmlDocument();
                                oXML.AppendChild(oXML.CreateElement("div"));
                                oXML.DocumentElement.InnerXml = cHtmlOut;
                                return oXML.DocumentElement;
                            }
                            catch (Exception ex2)
                            {
                                cError = ex2.Message; //for breakpoint
                                return cHtmlOut;
                            }
                        }
                    }
                }
            }

            public string EonicConfigValue(string SectionName, string ValueName)
            {
                return PtnConfigValue(SectionName, ValueName);
            }


            public string PtnConfigValue(string SectionName, string ValueName)
            {
                try
                {

                    if (SectionName?.ToLowerInvariant() == "payment")
                        return "";
                    if (ValueName != null && ValueName.ToLowerInvariant().Contains("password"))
                        return "";

                    // Use GetConfigSection which properly caches per section
                    var config = GetConfigSection(SectionName);

                    if (config == null)
                    {
                        return "";
                    }
                    else
                    {
                        // Return empty string if config value doesn't exist
                        return config[ValueName] ?? "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }
            }

            public string ServerVariable(string ValueName)
            {
                try
                {
                    if (myWeb != null)
                    {
                        return myWeb.moRequest.ServerVariables[ValueName];
                    }
                    else
                    {
                        return "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }
            }

            public string SessionVariable(string ValueName)
            {
                try
                {
                    if (myWeb != null)
                    {
                        return Convert.ToString(myWeb.moSession[ValueName]);
                    }
                    else
                    {
                        return "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }
            }

            public string GetContentLocations(int nContentId)
            {

                return GetContentLocations(nContentId, false, 0, false);

            }

            public string GetContentLocations(int nContentId, bool bIncludePrimary)
            {

                return GetContentLocations(nContentId, bIncludePrimary, 0, false);

            }

            public string GetContentLocations(int nContentId, bool bIncludePrimary, int bExcludeLocation)
            {

                return GetContentLocations(nContentId, bIncludePrimary, 0, false);

            }

            public string GetContentLocations(int nContentId, bool bIncludePrimary, int nExcludeLocation, bool bShowHiddenPages)
            {
                // Use StringBuilder instead of string concatenation in loop for better performance
                try
                {
                    if (myWeb != null)
                    {
                        string cSql = $"SELECT l.nStructId As LocationID FROM dbo.tblContentStructure s INNER JOIN dbo.tblAudit a ON s.nauditid = a.nauditKey INNER JOIN dbo.tblContentLocation l ON s.nStructKey = l.nStructId WHERE nContentId = {nContentId}";

                        if (bIncludePrimary)
                            cSql += " AND (l.bPrimary = 0) ";
                        if (nExcludeLocation > 0)
                            cSql += " And (l.nStructId <> " + nExcludeLocation + ") ";
                        if (!bShowHiddenPages)
                            cSql += " And (a.dExpireDate Is NULL Or a.dExpireDate >= GETDATE()) And (a.dPublishDate Is NULL Or a.dPublishDate <= GETDATE()) And (a.nStatus <> 0) ";

                        cSql += " ORDER BY s.cStructName ";

                        var locationsBuilder = new System.Text.StringBuilder();
                        using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(cSql))
                        {
                            while (oDr.Read())
                            {
                                if (locationsBuilder.Length > 0)
                                    locationsBuilder.Append(",");
                                locationsBuilder.Append(oDr[0].ToString());
                            }
                        }

                        return locationsBuilder.ToString();
                    }
                    return "";
                }
                catch (Exception)
                {
                    return "";
                }
            }
            public XmlElement GetSpecsOnPageItems(string pageId, string artId)
            {
                try
                {

                    int nPgId = Convert.ToInt16(pageId);


                    Protean.Cms myCMS = new Protean.Cms(myWeb.moCtx);
                    myCMS.InitializeVariables();
                    myCMS.mnPageId = nPgId;
                    myCMS.ibIndexMode = true;
                    myCMS.mbAdminMode = false;
                    XmlDocument myPageXml = myCMS.GetPageXML();

                    XmlElement grpElmt = myPageXml.CreateElement("group");
                    foreach (XmlElement SpecElmt in myPageXml.SelectNodes("descendant-or-self::Spec"))
                    {
                        string name = SpecElmt.GetAttribute("name");
                        if (name != "")
                        {
                            if (grpElmt.SelectSingleNode($"Spec[@name='{name}']") == null)
                            {
                                SpecElmt.InnerText = "";
                                grpElmt.AppendChild(SpecElmt);
                            }
                        }
                    }

                    if (artId != "")
                    {


                    };


                    return grpElmt;
                }
                catch (Exception)
                {
                    return null;
                }
            }
            public string GetDirIdFromFref(string fRef)
            {

                string[] ids;

                ids = myWeb.moDbHelper.getObjectsByRef(Cms.dbHelper.objectTypes.Directory, fRef);

                if (ids != null)
                {
                    return ids[0];
                }
                else
                {
                    return "";
                }

            }
            //GetContentIdFromOrder(string orderRef, string ContentName)
            public string GetContentIdFromOrder(string orderRef, string ContentName)
            {
                if (orderRef.Contains("V4-"))
                {
                    orderRef = orderRef.Replace("V4-", "");
                }
                string nContentID = myWeb.moDbHelper.getContentIdFromOrder(orderRef, ContentName);

                if (nContentID != "")
                {
                    return nContentID.ToString();
                }
                else
                {
                    return "0";
                }

            }
            public string GetPageIdFromFref(string fRef)
            {

                string[] ids;

                ids = myWeb.moDbHelper.getObjectsByRef(Cms.dbHelper.objectTypes.ContentStructure, fRef);

                if (ids != null)
                {
                    return ids[0];
                }
                else
                {
                    return "";
                }

            }

            public string GetContentIdFromFref(string fRef)
            {

                try
                {
                    long ids;
                    myWeb.moDbHelper.ResetConnection(myWeb.moDbHelper.DatabaseConnectionString);
                    ids = myWeb.moDbHelper.getObjectByRef(Cms.dbHelper.objectTypes.Content, fRef);

                    if (!(ids == 0L))
                    {
                        return ids.ToString();
                    }
                    else
                    {
                        return "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }

            }

            public string GetProductGroupIdFromFref(string fRef)
            {

                try
                {
                    long ids;
                    myWeb.moDbHelper.ResetConnection(myWeb.moDbHelper.DatabaseConnectionString);
                    ids = myWeb.moDbHelper.getObjectByRef(Cms.dbHelper.objectTypes.CartProductCategories, fRef);
                    if (!(ids == 0L))
                    {
                        return ids.ToString();
                    }
                    else
                    {
                        return "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }

            }

            public string RelateProductToGroup(long ProductId, long ProductGroupId)
            {

                string ids;
                myWeb.moDbHelper.ResetConnection(myWeb.moDbHelper.DatabaseConnectionString);
                ids = myWeb.moDbHelper.insertProductGroupRelation(ProductId, ProductGroupId.ToString());
                return ids;

            }


            public string GetPageFref(int nPageId)
            {

                return myWeb.moDbHelper.getFRefFromPageId(nPageId);

            }


            public XmlElement GetUserXML(int nId)
            {

                return myWeb.moDbHelper.GetUserXML(nId);

            }

            public string FlattenNodeXml(XPathNodeIterator oContextNode)
            {
                try
                {
                    oContextNode.MoveNext();
                    return Convert.ToString(oContextNode.Current.InnerXml);
                }
                catch (Exception)
                {
                    return "";
                }
            }

            public int VirtualFileExists(string cVirtualPath)
            {
                try
                {
                    string cVP = goServer.MapPath(cVirtualPath);
                    if (File.Exists(cVP))
                    {
                        return 1;
                    }
                    else
                    {
                        return 0;
                    }
                }
                catch (Exception)
                {
                    return 0;
                }
            }

            public int CompareDateIsNewer(string cOriginalPath, string cCheckNewerPath)
            {
                try
                {
                    string cOP = goServer.MapPath(cOriginalPath);
                    string cCNP = goServer.MapPath(cCheckNewerPath);
                    // Use FileInfo to reduce file system calls from 4 to 2
                    var cOPInfo = new FileInfo(cOP);
                    var cCNPInfo = new FileInfo(cCNP);

                    if (!cOPInfo.Exists || !cCNPInfo.Exists)
                    {
                        return 0;
                    }

                    if (cOPInfo.LastWriteTime > cCNPInfo.LastWriteTime)
                    {
                        return 1;
                    }
                    else
                    {
                        return 0;
                    }
                }
                catch (Exception)
                {
                    myWeb.PerfMon.Log("xmlTools", "CompareDateIsNewer - Error comparing " + cOriginalPath + " and " + cCheckNewerPath);
                    return 0;
                }
            }

            /// <summary>
            /// Optimized file check to determine if an image should be regenerated.
            /// Uses FileInfo pattern to reduce file system calls from 4 to 2 on Azure File Share.
            /// Supports three regeneration modes via ForceImageResizeMode config setting.
            /// </summary>
            /// <param name="sourcePath">Virtual path to source image</param>
            /// <param name="targetPath">Virtual path to target/resized image</param>
            /// <param name="requestForceCheck">True if ?imgRefresh=true in URL or forceCheck param - creates missing images but doesn't overwrite existing ones</param>
            /// <returns>True if image should be regenerated, false otherwise</returns>
            private bool ShouldRegenerateImage(string sourcePath, string targetPath, bool requestForceCheck = false)
            {
                try
                {
                    string sourcePhysical = goServer.MapPath(sourcePath);
                    string targetPhysical = goServer.MapPath(targetPath);

                    // Use FileInfo to batch file existence and timestamp checks
                    // This reduces round-trips to Azure File Share from 4 to 2
                    var sourceInfo = new FileInfo(sourcePhysical);
                    var targetInfo = new FileInfo(targetPhysical);

                    // Source must exist
                    if (!sourceInfo.Exists)
                    {
                        if (myWeb != null)
                        {
                            myWeb.PerfMon.Log("xmlTools", "ShouldRegenerateImage - Source does not exist: " + sourcePath);
                        }
                        return false;
                    }

                    // Target doesn't exist, regenerate needed
                    if (!targetInfo.Exists)
                    {
                        if (myWeb != null)
                        {
                            myWeb.PerfMon.Log("xmlTools", "ShouldRegenerateImage - Target does not exist, regeneration needed: " + targetPath);
                        }
                        return true;
                    }

                    // forceCheck=true means: create missing images but DON'T overwrite existing ones
                    // This is the same behavior as mode="true" - fast processing for bulk operations
                    if (requestForceCheck)
                    {
                        if (myWeb != null)
                        {
                            myWeb.PerfMon.Log("xmlTools", "ShouldRegenerateImage - forceCheck=true, target exists, skip regeneration");
                        }
                        return false;
                    }

                    // Check ForceImageResize config mode
                    string resizeMode = ForceImageResizeMode;

                    switch (resizeMode)
                    {
                        case "hard":
                            // Always regenerate
                            if (myWeb != null)
                            {
                                myWeb.PerfMon.Log("xmlTools", "ShouldRegenerateImage - Hard mode, always regenerate");
                            }
                            return true;

                        case "true":
                            // Target exists, don't regenerate (fast dev mode)
                            if (myWeb != null)
                            {
                                myWeb.PerfMon.Log("xmlTools", "ShouldRegenerateImage - True mode, target exists, skip regeneration");
                            }
                            return false;

                        default: // "false" or any other value
                            // Smart mode: Compare timestamps (LastWriteTime is cached after Exists check)
                            bool needsRegeneration = sourceInfo.LastWriteTime > targetInfo.LastWriteTime;

                            if (myWeb != null && needsRegeneration)
                            {
                                myWeb.PerfMon.Log("xmlTools", "ShouldRegenerateImage - Source is newer, regeneration needed");
                            }

                            return needsRegeneration;
                    }
                }
                catch (Exception ex)
                {
                    if (myWeb != null)
                    {
                        myWeb.PerfMon.Log("xmlTools", "ShouldRegenerateImage - Error: " + ex.Message);
                    }
                    return false;
                }
            }

            public string SaveImage(string imageUrl, string cVirtualPath)
            {

                try
                {
                    var oFS = new fsHelper(myWeb.moCtx);

                    // Get the file system parent folder of the first level folder incase it is mapped in IIS
                    string FirstFolder = cVirtualPath.TrimStart('/').Substring(0, cVirtualPath.TrimStart('/').IndexOf("/"));
                    string imgPath = goServer.MapPath("/" + FirstFolder + "/");
                    var newDir = new DirectoryInfo(imgPath);
                    oFS.mcStartFolder = newDir.Parent.FullName;

                    //handling for a mapped folder of a different name
                    if (newDir.Name != "images") {
                        cVirtualPath = cVirtualPath.Replace("images", newDir.Name);
                    }
                    // 'check to see if images path is mapped.
                    // If cVirtualPath.StartsWith("/images/") Then
                    // Dim imgPath As String = goServer.MapPath("/images/")
                    // Dim newDir As New DirectoryInfo(imgPath)
                    // oFS.mcStartFolder = newDir.Parent.FullName
                    // Else
                    // oFS.mcStartFolder = goServer.MapPath("/")
                    // End If

                    string savedFile = oFS.SaveFile(imageUrl, cVirtualPath);
                    if (newDir.Name != "images")
                    {
                        savedFile = savedFile.Replace(newDir.Name, "images");
                    }
                        return savedFile;
                }
                catch (Exception ex)
                {
                    if (IsDebugMode)
                    {
                        return ex.Message;
                    }

                    return "";
                }
            }

            public string EncryptPassword(string sPassword)
            {
                // RJP 7 Nov 2012. Amended HashString to add use of config setting.
                try
                {
                    // Encrypt password.
                    sPassword = Tools.Encryption.HashString(sPassword, (myWeb.moConfig["MembershipEncryption"]).ToLower(), true); // plain - md5 - sha1
                                                                                                                                  // RJP removed the following two lines as they appear to be doing nothing  the encrypted string.
                                                                                                                                  // sPassword = Protean.Tools.Xml.EncodeForXml(sPassword)
                                                                                                                                  // sPassword = Protean.Tools.Xml.convertEntitiesToCodes(sPassword)
                    return sPassword;
                }
                catch (Exception)
                {
                    return "encryptionFailed";
                }
            }

            public string GenerateHashFromEncryptedPassword(string encryptionKey, string sPassword)
            {
                try
                {
                    // Decrypt password using provided key.
                    string sPlainPassword = Tools.Encryption.DecryptData(encryptionKey, sPassword);
                    // Encrypt using the protean.
                    sPassword = EncryptPassword(sPlainPassword);

                    return sPassword;
                }
                catch (Exception)
                {
                    return "encryptionFailed";
                }
            }

            public string ImageSize(string cVirtualPath)
            {

                try
                {
                    if (VirtualFileExists(cVirtualPath) > 0)
                    {
                        var oURI = new Uri(goServer.MapPath(cVirtualPath));
                        BitmapSource imageFromFile = BitmapFrame.Create(oURI);
                        int nWidth = imageFromFile.PixelWidth;
                        int nHeight = imageFromFile.PixelHeight;
                        oURI = null;
                        imageFromFile = null;
                        return nWidth + "x" + nHeight;
                    }
                    else
                    {
                        return "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }
            }

            public string ImageWidth(string cVirtualPath)
            {

                try
                {
                    if (VirtualFileExists(cVirtualPath) > 0)
                    {
                        BitmapSource imageFromFile = BitmapFrame.Create(new Uri(goServer.MapPath(cVirtualPath)));
                        int nWidth = imageFromFile.PixelWidth;
                        imageFromFile = null;
                        return nWidth.ToString();
                    }
                    else
                    {
                        return "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }
            }

            public string ImageHeight(string cVirtualPath)
            {

                try
                {
                    if (VirtualFileExists(cVirtualPath) > 0)
                    {
                        BitmapSource imageFromFile = BitmapFrame.Create(new Uri(goServer.MapPath(cVirtualPath)));
                        int nWidth = imageFromFile.PixelHeight;
                        imageFromFile = null;
                        return nWidth.ToString();
                    }
                    else
                    {
                        return "";
                    }
                }
                catch (Exception)
                {
                    return "";
                }
            }


            // Public Function getShippingMethods(ByVal nWeight As Decimal, ByVal nPrice As Decimal, ByVal nQuantity As Integer) As XmlElement

            // Dim xmlResult As XmlElement = myWeb.moPageXml.CreateElement("ShippingMethods")
            // Dim xmlShippingMethods As XmlElement = myWeb.moPageXml.CreateElement("ShippingMethods")
            // Dim xmlTemp As XmlElement


            // 'get all the shipping options for a given shipping weight and price
            // Dim strSql As New Text.StringBuilder
            // strSql.Append("Select opt.cShipOptCarrier, opt.cShipOptTime, ")
            // strSql.Append("dbo.fxn_shippingTotal(opt.nShipOptKey, " & nPrice.ToString & ", " & nQuantity.ToString & ", " & nWeight.ToString & ") As nShippingTotal, ")
            // strSql.Append("tblCartShippingLocations.cLocationNameShort, tblCartShippingLocations.cLocationISOa2 ")

            // strSql.Append("FROM tblCartShippingLocations ")
            // strSql.Append("INNER JOIN tblCartShippingRelations On tblCartShippingLocations.nLocationKey = tblCartShippingRelations.nShpLocId ")
            // strSql.Append("RIGHT OUTER JOIN tblCartShippingMethods As opt ")
            // strSql.Append("INNER JOIN tblAudit On opt.nAuditId = tblAudit.nAuditKey On tblCartShippingRelations.nShpOptId = opt.nShipOptKey ")

            // strSql.Append("WHERE (opt.nShipOptQuantMin <= 0 Or opt.nShipOptQuantMin <= " & nQuantity.ToString & ") ")
            // strSql.Append("And (opt.nShipOptQuantMax <= 0 Or opt.nShipOptQuantMax >= " & nQuantity.ToString & ") ")
            // strSql.Append("And (opt.nShipOptPriceMin <= 0 Or opt.nShipOptPriceMin <= " & nPrice.ToString & ") ")
            // strSql.Append("And (opt.nShipOptWeightMin <= 0 Or opt.nShipOptWeightMin <= " & nWeight.ToString & ") ")
            // strSql.Append("And (opt.cCurrency Is NULL Or opt.cCurrency = '' OR opt.cCurrency = '') ")
            // strSql.Append("AND (tblAudit.nStatus > 0) ")
            // strSql.Append("AND (tblAudit.dPublishDate = 0 OR tblAudit.dPublishDate IS NULL OR tblAudit.dPublishDate <= " & Protean.Tools.Database.SqlDate(Now) & ") ")
            // strSql.Append("AND (tblAudit.dExpireDate = 0 OR tblAudit.dExpireDate IS NULL OR tblAudit.dExpireDate >= " & Protean.Tools.Database.SqlDate(Now) & ") ")


            // Dim oDs As DataSet = myWeb.moDbHelper.GetDataSet(strSql.ToString, "Method", "ShippingMethods", )
            // xmlShippingMethods.InnerXml = oDs.GetXml()

            // 'move all the shipping methods up a level
            // For Each xmlTemp In xmlShippingMethods.SelectNodes("ShippingMethods/Method")
            // xmlShippingMethods.AppendChild(xmlTemp)
            // Next

            // For Each xmlTemp In xmlShippingMethods.SelectNodes("ShippingMethods")
            // xmlShippingMethods.RemoveChild(xmlTemp)
            // Next


            // Return xmlShippingMethods

            // End Function


            /// <summary>
            /// Loads an image and creates a resized image in the same directory adding a suffix.
            /// </summary>
            /// <param name="cVirtualPath"></param>
            /// <param name="maxWidth"></param>
            /// <param name="maxHeight"></param>
            /// <param name="sSuffix"></param>
            /// <returns></returns>
            /// <remarks></remarks>
            public string ResizeImage(string cVirtualPath, long maxWidth, long maxHeight, string sSuffix)
            {
                try
                {
                    return ResizeImage(cVirtualPath, maxWidth, maxHeight, "", sSuffix, 99, false, false);
                }
                catch (Exception)
                {
                    return "Error";
                }
            }

            public string ResizeImage(string cVirtualPath, long maxWidth, long maxHeight, string sSuffix, int nCompression)
            {
                try
                {
                    return ResizeImage(cVirtualPath, maxWidth, maxHeight, "", sSuffix, nCompression, false, false);
                }
                catch (Exception)
                {
                    return "Error";
                }
            }

            public string ResizeImage(string cVirtualPath, long maxWidth, long maxHeight, string sPrefix, string sSuffix, int nCompression)
            {
                string newFilepath = string.Empty;
                try
                {
                    return ResizeImage(cVirtualPath, maxWidth, maxHeight, sPrefix, sSuffix, nCompression, false, false);
                }
                catch (Exception ex)
                {
                    return "Error - " + ex.Message;
                }
            }

            public string ResizeImage(string cVirtualPath, long maxWidth, long maxHeight, string sPrefix, string sSuffix, int nCompression, bool noStretch)
            {
                string newFilepath = string.Empty;
                try
                {
                    return ResizeImage(cVirtualPath, maxWidth, maxHeight, sPrefix, sSuffix, nCompression, noStretch, false);
                }
                catch (Exception ex)
                {
                    return "Error - " + ex.Message;
                }
            }

            public string ResizeImage(string cVirtualPath, long maxWidth, long maxHeight, string sPrefix, string sSuffix, int nCompression, bool noStretch, bool isCrop)
            {
                string newFilepath = string.Empty;
                try
                {
                    return ResizeImage2(cVirtualPath, maxWidth, maxHeight, sPrefix, sSuffix, nCompression, noStretch, isCrop, false, null, null);
                }
                catch (Exception ex)
                {
                    return "Error - " + ex.Message;
                }
            }

            public string ResizeImage(string cVirtualPath, long maxWidth, long maxHeight, string sPrefix, string sSuffix, int nCompression, bool noStretch, bool isCrop, bool forceCheck)
            {
                string newFilepath = string.Empty;
                try
                {
                    return ResizeImage2(cVirtualPath, maxWidth, maxHeight, sPrefix, sSuffix, nCompression, noStretch, isCrop, forceCheck, null, null);
                }
                catch (Exception ex)
                {
                    return "Error - " + ex.Message;
                }
            }

            public string ResizeImage(string cVirtualPath, long maxWidth, long maxHeight, string sPrefix, string sSuffix, int nCompression, bool noStretch, bool isCrop, bool forceCheck, string WatermarkText, string copyright)
            {
                string newFilepath = string.Empty;
                try
                {
                    return ResizeImage2(cVirtualPath, maxWidth, maxHeight, sPrefix, sSuffix, nCompression, noStretch, isCrop, forceCheck, WatermarkText, copyright);
                }
                catch (Exception ex)
                {
                    return "Error - " + ex.Message;
                }
            }




            public string ResizeImage2(string cVirtualPath, long maxWidth, long maxHeight,  string sPrefix, string sSuffix, int nCompression, bool noStretch, bool isCrop, bool forceCheck)
            {
                try
                {
                    return ResizeImage2(cVirtualPath, maxWidth, maxHeight, sPrefix, sSuffix, nCompression, noStretch, isCrop, forceCheck, null, null);
                }
                catch (Exception ex)
                {
                    return "Error - " + ex.Message;
                }
            }


            public string ResizeImage2(string cVirtualPath, long maxWidth, long maxHeight, string sPrefix, string sSuffix, int nCompression, bool noStretch, bool isCrop, bool forceCheck, string WatermarkText, string copyright)
            {
                string newFilepath = "";
                string cProcessInfo = "Resizing - " + cVirtualPath;


                try
                {
                    if (cVirtualPath == "") {
                        cVirtualPath = awaitingImgPath;
                    }

                    // Use cached JpegQuality property to avoid repeated config lookups
                    if (myWeb != null)
                    {
                        if (nCompression == 0) { 
                            nCompression = JpegQuality;
                        }
                    }

                    // PerfMon.Log("xmlTools", "ResizeImage - Start")
                    if (myWeb != null)
                    {
                        if (myWeb.moRequest is null)
                        {
                        }
                        else
                        {
                            try
                            {
                                if (!String.IsNullOrWhiteSpace(myWeb.moRequest["imgRefresh"]))
                                {
                                    forceCheck = true;
                                }
                            }
                            catch (Exception)
                            {
                                cProcessInfo = "test";
                            }
                        }
                    }

                   // myWeb.PerfMon.Log("xmlTools", "FORCEcheck - " + forceCheck.ToString());
                    cVirtualPath = cVirtualPath.Replace("%20", " ");
                    // calculate the new filename
                    // dim get the filename
                    string filename = cVirtualPath.Substring(cVirtualPath.LastIndexOf("/") + 1);
                    string filetype = filename.Substring(filename.LastIndexOf(".") + 1);
                    string directoryPath = cVirtualPath.Substring(0, cVirtualPath.LastIndexOf("/") + 1);
                    string cVirtualPath2 = directoryPath + sPrefix + filename;

                    cVirtualPath2 = cVirtualPath2.Replace( "//", "/");

                    switch (filetype ?? "")
                    {
                        case "pdf":
                        case "doc":
                        case "docx":
                        case "gif":
                            {
                                newFilepath = cVirtualPath2.Replace( "." + filetype, sSuffix + ".png");
                                break;
                            }

                        default:
                            {
                                newFilepath = cVirtualPath2.Replace( "." + filetype, sSuffix + "." + filetype);
                                break;
                            }
                    }

                    if (myWeb != null)
                    {
                        if (myWeb.bs5)
                        {
                            newFilepath = newFilepath.Replace("/ptn/", "/");
                        }
                        else
                        {
                            newFilepath = newFilepath.Replace("/ewcommon/", "/");
                        }
                    }

                    if (myWeb is null)
                    {
                        return newFilepath;
                    }
                    else
                    {
                        // Check if we should process images based on mode and admin status
                        // In production (non-admin), only process if:
                        // 1. ForceImageResize is "true" or "hard" (create/regenerate as needed)
                        // 2. OR ?imgRefresh=true in URL
                        bool shouldProcessImages = myWeb.mbAdminMode || forceCheck;

                        if (!shouldProcessImages)
                        {
                            string resizeMode = ForceImageResizeMode;
                            // In production, allow processing for "true" and "hard" modes
                            if (resizeMode == "true" || resizeMode == "hard")
                            {
                                shouldProcessImages = true;
                            }
                        }

                        if (!shouldProcessImages)
                        {
                            // Production mode with ForceImageResize="false" - just return path
                            return newFilepath;
                        }

                        myWeb.PerfMon.Log("xmlTools", "ResizeImage - Start");

                        // Use optimized ShouldRegenerateImage with forceCheck parameter
                        // Removed redundant VirtualFileExists check - ShouldRegenerateImage already validates source file existence
                        // This saves 50-100ms of Azure File Share latency per operation
                        if (ShouldRegenerateImage(cVirtualPath, newFilepath, forceCheck))
                        {
                            switch (filetype ?? "")
                            {
                                case "pdf":
                                    {

                                        var ihelp = new Tools.PDF();

                                        System.Threading.ThreadPool.SetMaxThreads(10, 10);
                                        var doneEvents = new System.Threading.ManualResetEvent[2];

                                        var newThumbnail = new Tools.PDF.PDFThumbNail();
                                        newThumbnail.FilePath = cVirtualPath;
                                        newThumbnail.newImageFilepath = newFilepath;
                                        newThumbnail.goServer = goServer;
                                        newThumbnail.maxWidth = (short)maxWidth;
                                        ihelp.GeneratePDFThumbNail(newThumbnail);


                                        // System.Threading.ThreadPool.QueueUserWorkItem(new System.Threading.WaitCallback((_) => ihelp.GeneratePDFThumbNail(newThumbnail)));
                                        newThumbnail = null;
                                        ihelp.Close();
                                        ihelp = null;
                                        break;
                                    }

                                default:
                                    {
                                        string cCheckServerPath = newFilepath.Substring(0, newFilepath.LastIndexOf("/") + 1);
                                        cCheckServerPath = goServer.MapPath(cCheckServerPath);
                                        // load the orignal image and resize
                                        var oImage = new Tools.Image(goServer.MapPath(cVirtualPath));
                                        oImage.KeepXYRelation = true;
                                        oImage.NoStretch = noStretch;
                                        oImage.IsCrop = isCrop;
                                        oImage.SetMaxSize((int)maxWidth, (int)maxHeight);
                                        if (copyright != null && copyright != "")
                                        {
                                            oImage.CopyrightText = copyright;
                                        }
                                        if (WatermarkText != null && WatermarkText != "") {
                                            oImage.AddWatermark(WatermarkText, "");
                                        }
                                       // myWeb.PerfMon.Log("xmlTools", "Saving - " + goServer.MapPath(newFilepath));
                                        oImage.Save(goServer.MapPath(newFilepath), nCompression, cCheckServerPath);
                                        var imgFile = new FileInfo(goServer.MapPath(newFilepath));
                                        var ptnImg = new Tools.Image("");
                                        ptnImg.TinifyKey = TinifyKey;
                                        ptnImg.CompressImage(imgFile, false);
                                        oImage.Close();
                                        oImage = null;
                                      //  myWeb.PerfMon.Log("xmlTools", "ResizeImage - End Saved");
                                        break;
                                    }

                            }

                            return newFilepath;
                        }
                        else
                        {
                            // ShouldRegenerateImage already validates source existence
                            // If it returns false, source either doesn't exist or target is up-to-date
                            // No need for additional VirtualFileExists call
                            return newFilepath;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // PerfMon.Log("xmlTools", "ResizeImage - End")
                    if (IsDebugMode)
                    {
                      //  myWeb.PerfMon.Log("xmlTools", "ResizeImage - ERROR");
                        stdTools.reportException(ref myWeb.msException, "xmlTools.xsltExtensions", "ResizeImage2", ex, vstrFurtherInfo: cProcessInfo);
                        return awaitingImgPath + "?error=" + ex.Message + " - " + ex.StackTrace;
                    }
                    else
                    {
                     //   myWeb.PerfMon.Log("xmlTools", "ResizeImage - ERROR" + ex.Message);
                        return awaitingImgPath + "error=" + ex.Message;
                    }
                }
            }

            public string CreateWebP(string cVirtualPath, string sForceCheck)
            {
                Boolean bForceCheck = false;
                if (sForceCheck.ToLower().Contains("true"))
                { bForceCheck = true; }

                return CreateWebPAlt(cVirtualPath, bForceCheck, 0);
            }

            public string CreateWebP(string cVirtualPath, string sForceCheck, short Compression)
            {
                Boolean bForceCheck = false;
                if (sForceCheck.ToLower().Contains("true"))
                { bForceCheck = true; }

                return CreateWebPAlt(cVirtualPath, bForceCheck, Compression);
            }

            public string CreateWebPAlt(string cVirtualPath, bool sForceCheck)
            {
                 return CreateWebPAlt(cVirtualPath, sForceCheck, 0);
            }

            public string CreateWebPAlt(string cVirtualPath, bool forceCheck, short Compression)
            {
                string cProcessInfo = string.Empty;
                try
                {

                    if (string.IsNullOrEmpty(cVirtualPath))
                    {

                        return awaitingImgPath;
                    }
                    else
                    {
                        // Use cached WebPQuality property
                        if (Compression > 0) {
                            cProcessInfo = "overide quality";
                        }
                        short webpQuality = Compression;
                        if (Compression == 0) { 
                            webpQuality = WebPQuality;
                        }
                        cVirtualPath = cVirtualPath.Replace("%20", " ");

                        string filename = cVirtualPath.Substring(cVirtualPath.LastIndexOf("/") + 1);
                        string filetype = filename.Substring(filename.LastIndexOf(".") + 1);
                        string directoryPath = cVirtualPath.Substring(0, cVirtualPath.LastIndexOf("/") + 1);


                        string webpFileName = cVirtualPath.Replace( "." + filetype, ".webp");
                        string newFilepath = string.Empty;

                        // Check if we should process WebP based on mode and admin status
                        // In production (non-admin), only process if:
                        // 1. ForceImageResize is "true" or "hard" (create/regenerate as needed)
                        // 2. OR ?imgRefresh=true in URL
                        bool shouldProcessImages = myWeb.mbAdminMode || forceCheck;

                        if (!shouldProcessImages)
                        {
                            string resizeMode = ForceImageResizeMode;
                            // In production, allow processing for "true" and "hard" modes
                            if (resizeMode == "true" || resizeMode == "hard")
                            {
                                shouldProcessImages = true;
                            }
                        }

                        if (!shouldProcessImages)
                        {
                            // Production mode with ForceImageResize="false" - just return path without checking
                            return webpFileName;
                        }

                        // Use ShouldRegenerateImage with forceCheck to respect ForceImageResize modes
                        // This integrates WebP generation with the same smart caching logic
                        if (ShouldRegenerateImage(cVirtualPath, webpFileName, forceCheck))
                        {
                            using (var bitmap = SKBitmap.Decode(goServer.MapPath(cVirtualPath)))
                            {
                                if (bitmap != null)
                                {
                                    using (var image = SKImage.FromBitmap(bitmap))
                                    using (var data = image.Encode(SKEncodedImageFormat.Webp, webpQuality))
                                    using (var saveImageStream = File.OpenWrite(goServer.MapPath(webpFileName)))
                                    {
                                        data.SaveTo(saveImageStream);
                                    }
                                }
                            }
                        }

                        return webpFileName;
                    }
                }


                catch (Exception ex)
                {
                    if (IsDebugMode)
                    {
                        // reportException("xmlTools.xsltExtensions", "ResizeImage2", ex, , cProcessInfo)
                        return awaitingImgPath + "?Error=" + ex.Message + " - " + ex.StackTrace;
                    }
                    else
                    {
                        return awaitingImgPath + "?Error=" + ex.Message;
                    }

                }
            }

            public string CreateWebP(string cVirtualPath)
            {
                string cProcessInfo = string.Empty;
                try
                {
                    return CreateWebPAlt(cVirtualPath, false);
                }
                catch (Exception ex)
                {
                    if (IsDebugMode)
                    {
                        // reportException("xmlTools.xsltExtensions", "ResizeImage2", ex, , cProcessInfo)
                        return awaitingImgPath + "?Error=" + ex.Message + " - " + ex.StackTrace;
                    }
                    else
                    {
                        return awaitingImgPath + "?Error=" + ex.Message;
                    }
                }
            }


            public string Watermark(string cVirtualPath, long maxWidth, long maxHeight, string sPrefix, string sSuffix, int nCompression, bool noStretch, bool isCrop, bool forceCheck, string WatermarkText, string WatermarkImage)
            {
                string newFilepath = "";
                string cProcessInfo = "Resizing - " + cVirtualPath;
                try
                {
                    // PerfMon.Log("xmlTools", "ResizeImage - Start")
                    if (myWeb.moRequest is null)
                    {
                    }

                    else
                    {
                        try
                        {
                            if (myWeb.moRequest["imgRefresh"] != "")
                            {
                                forceCheck = true;
                            }
                        }
                        catch (Exception)
                        {

                        }

                    }

                    cVirtualPath = cVirtualPath.Replace("%20", " ");
                    // calculate the new filename
                    // dim get the filename
                    string filename = cVirtualPath.Substring(cVirtualPath.LastIndexOf("/") + 1);
                    string filetype = filename.Substring(filename.LastIndexOf(".") + 1);
                    string directoryPath = cVirtualPath.Substring(0, cVirtualPath.LastIndexOf("/") + 1);
                    string cVirtualPath2 = directoryPath + sPrefix + filename;

                    cVirtualPath2 = cVirtualPath2.Replace( "//", "/");


                    switch (filetype ?? "")
                    {
                        case "pdf":
                        case "doc":
                        case "docx":
                        case "gif":
                            {
                                newFilepath = cVirtualPath2.Replace( "." + filetype, sSuffix + ".png");
                                break;
                            }

                        default:
                            {
                                newFilepath = cVirtualPath2.Replace( "." + filetype, sSuffix + "." + filetype);
                                break;
                            }
                    }

                    if (!myWeb.mbAdminMode & forceCheck == false)
                    {
                        // Check if we should process images in production
                        string resizeMode = ForceImageResizeMode;
                        if (resizeMode != "true" && resizeMode != "hard")
                        {
                            // Production mode with ForceImageResize="false" - just return path
                            return newFilepath.Replace(" ", "%20");
                        }
                    }

                    // Use optimized ShouldRegenerateImage with forceCheck parameter
                    // Replaced VirtualFileExists + CompareDateIsNewer (4 calls) with ShouldRegenerateImage (2 calls)
                    // Saves 100-200ms of Azure File Share latency per operation
                    if (ShouldRegenerateImage(cVirtualPath, newFilepath, forceCheck))
                    {
                        switch (filetype ?? "")
                        {
                            case "pdf":
                                {

                                    //var ihelp = new Tools.PDF.PDFThumbNail();

                                    //System.Threading.ThreadPool.SetMaxThreads(10, 10);
                                    //var doneEvents = new System.Threading.ManualResetEvent[2];

                                    //var newThumbnail = new Tools.PDF.PDFThumbNail();
                                    //newThumbnail.FilePath = cVirtualPath;
                                    //newThumbnail.newImageFilepath = newFilepath;
                                    //newThumbnail.goServer = goServer;
                                    //newThumbnail.maxWidth = (short)maxWidth;

                                    //System.Threading.ThreadPool.QueueUserWorkItem(new System.Threading.WaitCallback((_) => ihelp.GeneratePDFThumbNail(newThumbnail)));
                                    //newThumbnail = null;
                                    //ihelp.Close();
                                    //ihelp = null;
                                    break;
                                }

                            default:
                                {
                                    string cCheckServerPath = newFilepath.Substring(0, newFilepath.LastIndexOf("/") + 1);
                                    cCheckServerPath = goServer.MapPath(cCheckServerPath);
                                    // load the orignal image and resize
                                    var oImage = new Tools.Image(goServer.MapPath(cVirtualPath));
                                    oImage.KeepXYRelation = true;
                                    oImage.NoStretch = noStretch;
                                    oImage.IsCrop = isCrop;
                                    oImage.SetMaxSize((int)maxWidth, (int)maxHeight);

                                    if (!string.IsNullOrEmpty(WatermarkImage))
                                    {
                                        oImage.AddWatermark(WatermarkText, goServer.MapPath(WatermarkImage));
                                    }

                                    oImage.Save(goServer.MapPath(newFilepath), nCompression, cCheckServerPath);

                                    oImage.Close();
                                    oImage = null;
                                    break;
                                }

                        }

                        return newFilepath.Replace(" ", "%20");
                    }
                    else
                    {
                        // ShouldRegenerateImage already validates source existence
                        // If it returns false, source either doesn't exist or target is up-to-date
                        // No need for additional VirtualFileExists call
                        return newFilepath.Replace(" ", "%20");
                    }
                }
                catch (Exception ex)
                {
                    // PerfMon.Log("xmlTools", "ResizeImage - End")
                    if (IsDebugMode)
                    {
                        stdTools.reportException(ref myWeb.msException, "xmlTools.xsltExtensions", "ResizeImage2", ex, myWeb.moCtx, vstrFurtherInfo: cProcessInfo);
                        return awaitingImgPath + "?Error=" + ex.InnerException.Message + " - " + ex.Message + " - " + ex.StackTrace;
                    }
                    else
                    {
                        return awaitingImgPath + "?Error=" + ex.Message;
                    }

                }
            }


            public object ContentQuery(string cContentName, string cXpath, long nPrimaryId = 0L)
            {
                var oDocInstance = new XmlDocument();
                XmlElement targetElmt;
                XmlNode queryResult;
                string sSql;
                try
                {

                    targetElmt = oDocInstance.CreateElement("instance");
                    oDocInstance.AppendChild(targetElmt);
                    if (nPrimaryId > 0L)
                    {
                        sSql = "inner join tblContentLocation on tblContent.nContentKey = tblContentLocation.nContentId  where cContentName='" + cContentName + "' and tblContentLocation.bPrimary = true and tblContentLocation.nStructId=" + nPrimaryId;
                    }
                    else
                    {
                        sSql = "where cContentName='" + cContentName + "'";
                    }

                    targetElmt.InnerXml = myWeb.moDbHelper.getObjectInstance(Cms.dbHelper.objectTypes.Content, default, "where cContentName='" + cContentName + "'");

                    queryResult = oDocInstance.DocumentElement.SelectSingleNode(cXpath);
                    if (queryResult != null)
                    {
                        switch (queryResult.NodeType)
                        {
                            case XmlNodeType.Attribute:
                                {
                                    return queryResult.Value;
                                }
                            case XmlNodeType.Text:
                                {
                                    return queryResult.Value;
                                }
                            case XmlNodeType.Element:
                                {
                                    return queryResult;
                                }

                            default:
                                {
                                    return "Unrecognised NodeType";
                                }
                        }
                    }
                    else if (string.IsNullOrEmpty(targetElmt.SelectSingleNode("descendant-or-self::nContentKey").InnerText))
                    {
                        return "Error-ContentMissing";
                    }
                    else
                    {
                        return "Error-PathNotResolved: " + cXpath;
                    }
                }

                catch (Exception ex)
                {
                    return "Error-" + ex.Message;
                }

            }

            public object ContentQuery(string fRef)
            {
                var oDocInstance = new XmlDocument();
                XmlNode returnNode;
                try
                {

                    oDocInstance.LoadXml(myWeb.moDbHelper.getObjectInstance(Cms.dbHelper.objectTypes.Content, default, "where cContentForiegnRef='" + fRef + "'"));
                    returnNode = oDocInstance.DocumentElement;
                    return returnNode;
                }

                catch (Exception ex)
                {
                    return "Error-" + ex.Message;
                }

            }

            public string evaluateXpath(XPathNodeIterator nodes, string xpath)
            {
                try
                {
                    while (nodes.MoveNext())
                    {
                        var n = nodes.Current as XPathNavigator;
                        return n.Evaluate(xpath).ToString();
                    }
                }
                catch (Exception ex)
                {
                    return "Error - Not Deleted" + ex.Message;
                }
                return null;
            }

            public object evaluateXpathObj(XPathNodeIterator nodes, string xpath)
            {
                try
                {
                    while (nodes.MoveNext())
                    {
                        var n = nodes.Current as XPathNavigator;
                        return n.Evaluate(xpath);
                    }
                }
                catch (Exception ex)
                {
                    return "Error - Not Deleted" + ex.Message;
                }
                return null;
            }

            public string DeleteContent(string nContentId)
            {
                try
                {
                    if (Convert.ToInt64("0" + nContentId) > 0L)
                    {
                        return myWeb.moDbHelper.DeleteObject(Cms.dbHelper.objectTypes.Content, Convert.ToInt64(nContentId)).ToString();
                    }
                    else
                    {
                        return null;
                    }
                }

                catch (Exception ex)
                {
                    return "Error - Not Deleted" + ex.Message;
                }
            }

            public string DeletePage(string nPageId)
            {
                try
                {
                    if (Convert.ToInt64("0" + nPageId) > 0L)
                    {
                        return myWeb.moDbHelper.DeleteObject(Cms.dbHelper.objectTypes.ContentStructure, Convert.ToInt64(nPageId)).ToString();
                    }
                    else
                    {
                        return null;
                    }
                }

                catch (Exception ex)
                {
                    return "Error - Not Deleted" + ex.Message;
                }
            }

            public string UpdatePositions(long nContentId, string cPosition)
            {

                string cPositions;
                string[] aPositions;
                int i;

                try
                {

                    cPositions = GetContentLocations((int)nContentId, true);
                    aPositions = cPositions.Split(',');
                    for (i = 0; i <= aPositions.Length - 1; i++)
                        myWeb.moDbHelper.updatePagePosition(Convert.ToInt64(aPositions[i]), nContentId, cPosition);

                    return cPosition;
                }

                catch (Exception ex)
                {
                    return "Error - Changed Position" + ex.Message;
                }

            }
            /// <summary>
            /// Its a m
            /// </summary>
            /// <returns></returns>
            public object GetFilterButtons()
            {
                try
                {
                    XmlDocument oXformDoc;
                    string buttonName = string.Empty;
                    string projectPath = ProjectPath;
                    var oAdminXforms = new Cms.Admin.AdminXforms(ref myWeb);
                    oXformDoc = oAdminXforms.GetSiteManifest(myWeb.moConfig["cssFramework"]);

                    var xmlButtons = oXformDoc.CreateElement("buttons");
                    foreach (XmlElement oChoices in oXformDoc.SelectNodes("/PageLayouts/FilterTypes/Filter"))
                    {
                        var buttonElement = oXformDoc.CreateElement("button");
                        buttonElement.InnerText = oChoices.InnerText;
                        buttonElement.SetAttribute("name", oChoices.InnerText);
                        buttonElement.SetAttribute("filterType", oChoices.Attributes["type"].Value);
                        xmlButtons.AppendChild(buttonElement);

                    }
                    return xmlButtons;
                }

                catch (Exception ex)
                {
                    return "Error - Filter Buttons" + ex.Message;
                }


            }


            public object GetSelectOptions(string Query)
            {
                // Dim SelectDoc As New XmlDocument()
                XmlElement SelectElmt = myWeb.moPageXml.CreateElement("select1");
                string Query1 = "";
                string Query2 = "";
                string Query3 = "";
                string sql = string.Empty;
                try
                {


                    string[] QueryArr = Query.Split('.');
                    Query1 = QueryArr[0];
                    if (QueryArr.Length > 1)
                        Query2 = QueryArr[1];
                    if (QueryArr.Length > 2)
                        Query3 = QueryArr[2];
                    var oXfrms = new Cms.xForm(ref myWeb.msException);
                    oXfrms.moPageXML = myWeb.moPageXml;
                    switch (Query1 ?? "")
                    {
                        case "SiteTree":
                            {
                                XmlElement StructElmt = myWeb.GetStructureXML(myWeb.mnUserId, 0, 0, "Site", false, false, false, true, false, "MenuItem", "Menu");

                                foreach (XmlElement MenuElmt in StructElmt.SelectNodes("descendant-or-self::MenuItem"))
                                {
                                    string Label = MenuElmt.GetAttribute("name");
                                    string Value = MenuElmt.GetAttribute("id");
                                    foreach (XmlElement ParElmt in MenuElmt.SelectNodes("ancestor::MenuItem"))
                                        Label = "-" + Label;
                                    oXfrms.addOption(ref SelectElmt, Label, Value);
                                }

                                break;
                            }
                        case "Directory":
                            {
                                // Returns all of a specified type in the directory to specify the type use attribute "query2"

                                sql = "select nDirKey as value, cDirName as name from tblDirectory where cDirSchema='" + Query2 + "'";
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {                                   
                                    oXfrms.addOptionsFromSqlDataReader(SelectElmt, oDr);
                                }

                                break;
                            }

                        case "DirectoryName":
                            {
                                // Returns all of a specified type in the directory to specify the type use attribute "query2"

                                sql = "select cDirName as value, cDirName as name from tblDirectory where cDirSchema='" + Query2 + "'";
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOption(ref SelectElmt, "All", "all");
                                    oXfrms.addOptionsFromSqlDataReader(SelectElmt, oDr);
                                }

                                break;
                            }

                        case "ShippingMethods":
                            {
                                // Returns all of a specified type in the directory to specify the type use attribute "query2"

                                sql = "select nShipOptKey as value, cShipOptName as name from tblCartShippingMethods";
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOption(ref SelectElmt, "All", "all");
                                    oXfrms.addOptionsFromSqlDataReader(SelectElmt, oDr);
                                }

                                break;
                            }
                        case "Users":
                            {

                                // This is different from Directory in that it tries to format the users nicely
                                // We'll use a subquery to get the data and then reduce it down to the calculated columns which we can order
                                var subqueryBuilder = new System.Text.StringBuilder();
                                subqueryBuilder.Append("SELECT nDirKey").Append(",");
                                subqueryBuilder.Append("CAST(CAST(users.cDirXml as xml).query('string(/User[1]/FirstName[1])') as nvarchar(MAX)) As FirstName").Append(",");
                                subqueryBuilder.Append("CAST(CAST(users.cDirXml as xml).query('string(/User[1]/LastName[1])') as nvarchar(MAX)) As LastName").Append(",");
                                subqueryBuilder.Append("users.cDirName").Append(" ");
                                subqueryBuilder.Append("FROM dbo.tblDirectory users").Append(" ");

                                // Check whether we're filtering users by a parent id
                                if (Tools.Number.IsReallyNumeric(Query2) && Convert.ToInt32(Query2) > 0)
                                {
                                    subqueryBuilder.Append(string.Format("INNER JOIN dbo.fxn_getMembers({0},1,'User',0,0,GETDATE(),0) members", Query2)).Append(" ");
                                    subqueryBuilder.Append("ON users.nDirKey = members.nDirId").Append(" ");
                                }
                                subqueryBuilder.Append("WHERE users.cDirSchema='User'");

                                // Now reduce the query down to what is needed from it and in what order.
                                var queryBuilder = new System.Text.StringBuilder();
                                queryBuilder.Append("SELECT nDirKey As value").Append(",");
                                queryBuilder.Append("(FirstName + ' ' + LastName + ' (' + cDirName + ')') As name").Append(" ");
                                queryBuilder.Append(string.Format("FROM ({0}) u", subqueryBuilder.ToString())).Append(" ");
                                queryBuilder.Append("ORDER BY Lastname, FirstName");

                                // Dim oDr As System.Data.SqlClient.SqlDataReader = myWeb.moDbHelper.getDataReader(queryBuilder.ToString())
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(queryBuilder.ToString()))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader( SelectElmt, oDr);
                                }

                                break;
                            }

                        case "Content":
                            {

                                sql = "select nContentKey as value, cContentName as name from tblContent where cContentSchemaName='" + Query2 + "' order by cContentName ASC";
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader( SelectElmt, oDr);
                                }

                                break;
                            }

                        case "CartStatus":
                            {
                                foreach (Protean.Cms.Cart.cartProcess process in Enum.GetValues(typeof(Cms.Cart.cartProcess)))
                                    oXfrms.addOption(ref SelectElmt, process.ToString(), process.ToString("D"));
                                break;
                            }

                        case "Language":
                            {

                                if (myWeb.goLangConfig != null)
                                {
                                    oXfrms.addOption(ref SelectElmt, myWeb.goLangConfig.GetAttribute("default"), myWeb.goLangConfig.GetAttribute("code"));
                                    foreach (XmlElement langNode in myWeb.goLangConfig.SelectNodes("Language"))
                                        oXfrms.addOption(ref SelectElmt, langNode.GetAttribute("systemName"), langNode.GetAttribute("code"));
                                }
                                else
                                {
                                    oXfrms.addOption(ref SelectElmt, "English-UK", "en-gb");
                                }

                                break;
                            }

                        case "Countries":
                            {
                                var oCart = new Cms.Cart(ref myWeb);
                                oCart.populateCountriesDropDown(ref oXfrms, ref SelectElmt, "");
                                break;
                            }

                        case "CountriesId":
                            {
                                var oCart = new Cms.Cart(ref myWeb);
                                oCart.populateCountriesDropDown(ref oXfrms, ref SelectElmt, "", true);
                                break;
                            }
                        case "CountriesISOa2":
                            {
                                var oCart = new Cms.Cart(ref myWeb);
                                oCart.populateCountriesDropDown(ref oXfrms, ref SelectElmt, "ISOa2");
                                break;
                            }
                        case "Currency":
                            {
                                XmlNode moPaymentCfg;
                                moPaymentCfg = (XmlNode)WebConfigurationManager.GetWebApplicationSection("protean/payment");
                                foreach (XmlElement oCurrencyElmt in moPaymentCfg.SelectNodes("currencies/Currency"))
                                    // going to need to do something about languages
                                    oXfrms.addOption(ref SelectElmt, oCurrencyElmt.SelectSingleNode("name").InnerText, oCurrencyElmt.GetAttribute("ref"));
                                break;
                            }

                        case "Library":
                            {

                                string ProviderName = string.Empty;
                                Type calledType;
                                string classPath = string.Empty;
                                string methodName = string.Empty;

                                Protean.ProviderSectionHandler moPrvConfig = (Protean.ProviderSectionHandler)WebConfigurationManager.GetWebApplicationSection("protean/messagingProviders");
                                var assemblyInstance = Assembly.Load(moPrvConfig.Providers[ProviderName].Type);
                                calledType = assemblyInstance.GetType(classPath, true);

                                var o = Activator.CreateInstance(calledType);

                                var args = new object[2];
                                args[0] = SelectElmt;

                                calledType.InvokeMember(methodName, BindingFlags.InvokeMethod, null, o, args);
                                break;
                            }


                        case "FolderList":
                            {

                                fsHelper.LibraryType library = 0; object output = "";
                                if (Tools.EnumUtility.TryParse(typeof(Protean.fsHelper.LibraryType), Query2, false, ref output))
                                {

                                    string path = fsHelper.GetFileLibraryPath(library);
                                    if (!string.IsNullOrEmpty(path))
                                    {

                                        var rootfolder = new DirectoryInfo(myWeb.goServer.MapPath("/") + path.Trim(@"/\".ToCharArray()));
                                        string prefixFolderPath = rootfolder.FullName.Substring(0, rootfolder.FullName.LastIndexOf(@"\"));


                                        if (rootfolder.Exists)
                                        {
                                            List<string> folderList = fsHelper.EnumerateFolders(rootfolder);
                                            string tidypath = "";
                                            foreach (string folderPath in folderList)
                                            {
                                                tidypath = folderPath.Replace(prefixFolderPath, "").Replace(@"\", "/");
                                                oXfrms.addOption(ref SelectElmt, tidypath, tidypath);
                                            }
                                        }

                                    }


                                }

                                break;
                            }
                        case "FileList":
                            {

                                string path = myWeb.goServer.MapPath("/") + Query2.Trim(@"/\".ToCharArray());
                                if (!string.IsNullOrEmpty(path))
                                {

                                    var rootfolder = new DirectoryInfo(path);

                                    FileInfo[] files = rootfolder.GetFiles();

                                    foreach (var fi in files)
                                    {
                                        string cExt = fi.Extension.ToLower();
                                        string tidypath = "/" + Query2.Trim(@"/\".ToCharArray()) + "/" + fi.Name;

                                        oXfrms.addOption(ref SelectElmt, fi.Name.Replace(fi.Extension, ""), tidypath);

                                    }

                                }

                                break;
                            }

                        case "CodeGroups":
                            {
                                // Returns all of a specified type in the directory to specify the type use attribute "query2"

                                sql = "select nCodeKey as value, cCodeName as name from tblCodes where nCodeParentId is NULL or nCodeParentId = 0";
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader( SelectElmt, oDr);
                                }

                                break;
                            }
                        case "Lookup":
                            {
                                // Returns all of a specified type in the directory to specify the type use attribute "query2"
                                if (!string.IsNullOrEmpty(Query3))
                                {
                                    switch (Query3 ?? "")
                                    {
                                        case "sortaz":
                                            {
                                                // check sorting is present
                                                sql = "select cLkpValue as value, cLkpKey as name from tblLookup where cLkpCategory like '" + Query2 + "' order by cLkpKey, nDisplayOrder, nLkpID";
                                                break;
                                            }
                                    }
                                }
                                else
                                {
                                    sql = "select cLkpValue as value, cLkpKey as name from tblLookup where cLkpCategory like '" + Query2 + "' order by nDisplayOrder, nLkpID";
                                }

                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader(SelectElmt, oDr);
                                }

                                break;
                            }
                        case "availableIcons":
                            {
                                string iconPath = "/ewcommon/icons/icons.xml";
                                if (myWeb.bs5)
                                    iconPath = "/ptn/core/icons/icons.xml";
                                
                                string addonIconPath = "/ptn-addons/core/icons/icons.xml";
                                if (File.Exists(goServer.MapPath(addonIconPath))) {
                                    iconPath = addonIconPath;
                                }

                                if (File.Exists(goServer.MapPath(iconPath)))
                                {
                                    var newXml = new XmlDocument();
                                    newXml.PreserveWhitespace = true;
                                    newXml.Load(goServer.MapPath(iconPath));
                                    SelectElmt.InnerXml = newXml.DocumentElement.InnerXml;
                                }

                                break;
                            }

                        case "themePresets":
                            {
                                var moThemeConfig = GetConfigSection("theme");
                                string currenttheme = moThemeConfig?["CurrentTheme"];

                                if (!string.IsNullOrEmpty(currenttheme) && File.Exists(goServer.MapPath("/ewthemes/" + currenttheme + "/themeManifest.xml")))
                                {
                                    var newXml = new XmlDocument();
                                    newXml.PreserveWhitespace = true;
                                    newXml.Load(goServer.MapPath("/ewthemes/" + currenttheme + "/themeManifest.xml"));
                                    foreach (XmlElement oElmt in newXml.SelectNodes("/Theme/Presets/Preset"))
                                    {
                                        var ItemElmt = SelectElmt.OwnerDocument.CreateElement("item");
                                        var LabelElmt = SelectElmt.OwnerDocument.CreateElement("label");
                                        LabelElmt.InnerText = oElmt.GetAttribute("name");
                                        ItemElmt.AppendChild(LabelElmt);
                                        var ValueElmt = SelectElmt.OwnerDocument.CreateElement("value");
                                        ValueElmt.InnerText = oElmt.GetAttribute("name");
                                        ItemElmt.AppendChild(ValueElmt);
                                        SelectElmt.AppendChild(ItemElmt);
                                    }
                                }

                                break;
                            }

                        case "ProductGroups":
                            {

                                sql = "select nCatKey as value, cCatName as name from tblCartProductCategories";
                                if (!string.IsNullOrEmpty(Query2))
                                {
                                    sql = sql + " where cCatSchemaName='" + Query2 + "'";
                                }
                                sql = sql + " order by cCatName";
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader( SelectElmt, oDr);
                                }

                                break;
                            }
                        case "Subscriptions":
                            {

                                string sSql = "SELECT nContentKey as value, cContentName as name  FROM tblContent LEFT OUTER JOIN tblCartCatProductRelations ON tblContent.nContentKey = tblCartCatProductRelations.nContentId WHERE (tblContent.cContentSchemaName = 'Subscription') Order By tblCartCatProductRelations.nDisplayOrder";
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sSql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader( SelectElmt, oDr);
                                }
                                break;
                            }

                        case "ContentTypes":
                            {

                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable("SELECT cContentSchemaName as name, cContentSchemaName as value FROM tblContent GROUP BY cContentSchemaName ORDER BY cContentSchemaName"))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader(SelectElmt, oDr);
                                }
                                break;
                            }

                        default:
                            {
                                sql = Query1;
                                using (SqlDataReader oDr = myWeb.moDbHelper.getDataReaderDisposable(sql))  // Done by nita on 6/7/22
                                {
                                    oXfrms.addOptionsFromSqlDataReader(SelectElmt, oDr);
                                }

                                break;
                            }
                    }

                    // Return cPosition
                    oXfrms = default;

                    return SelectElmt;
                }

                catch (Exception ex)
                {
                    return "Error - Changed Position" + ex.Message;
                }

            }

            public object GetSelectOptions(string ProviderName, string classPath, string methodName)
            {
                // Dim SelectDoc As New XmlDocument()
                XmlElement SelectElmt = myWeb.moPageXml.CreateElement("select1");

                try
                {
                    var aMethodName = default(string[]);
                    if (methodName.Contains("."))
                    {
                        aMethodName = methodName.Split('.');
                        methodName = aMethodName[0];
                    }

                    Protean.ProviderSectionHandler moPrvConfig = (Protean.ProviderSectionHandler)WebConfigurationManager.GetWebApplicationSection("protean/messagingProviders");
                    // Dim assemblyInstance As [Assembly] = [Assembly].Load(moPrvConfig.Providers(ProviderName).Type)
                    // 
                    System.Configuration.ProviderSettings ourProvider;
                    if (moPrvConfig.Providers[ProviderName + "Local"] != null)
                    {
                        ourProvider = moPrvConfig.Providers[ProviderName + "Local"];
                    }
                    else
                    {
                        ourProvider = moPrvConfig.Providers[ProviderName];
                    }

                    Assembly assemblyInstance;

                    if (ourProvider != null)
                    {

                        var pathObj = ourProvider.Parameters["path"];
                        var path = pathObj?.ToString();

                        if (!string.IsNullOrEmpty(path))
                        {
                            assemblyInstance = Assembly.LoadFrom(goServer.MapPath(path));
                        }
                        else
                        {
                            assemblyInstance = Assembly.Load(ourProvider.Type);
                        }
                    }
                    else
                    {
                        assemblyInstance = Assembly.Load(ProviderName);
                    }


                    var calledType = assemblyInstance.GetType(classPath, true);

                    var args = new object[1];
                    args[0] = myWeb;
                    var o = Activator.CreateInstance(calledType, args);

                    var args2 = new object[1];
                    args2[0] = SelectElmt;
                    if (aMethodName != null)
                    {
                        short i;
                        args2 = new object[aMethodName.Length];
                        args2[0] = SelectElmt;
                        var loopTo = (short)(aMethodName.Length - 1);
                        for (i = 1; i <= loopTo; i++)
                            args2[i] = aMethodName[i];

                    }

                    calledType.InvokeMember(methodName, BindingFlags.InvokeMethod, null, o, args2);

                    return SelectElmt;
                }

                catch (Exception ex)
                {
                    SelectElmt.InnerXml = "<item><label>GetSelectOptions Error - " + ex.Message + "</label><value>error</value></item>";

                    return SelectElmt;

                }

            }

            public object GetPageXml(string PageId, string xPath)
            {
                // Dim SelectDoc As New XmlDocument()
                XmlElement SelectElmt = myWeb.moPageXml.CreateElement("select1");
                XmlDocument oPageXml;
                try
                {
                    long existingPageId = myWeb.mnPageId;

                    var newWeb = new Cms(myWeb.moCtx);
                    newWeb.InitializeVariables();
                    newWeb.Open();
                    // newWeb.ibIndexMode = True
                    newWeb.mnPageId = Convert.ToInt32(PageId);
                    newWeb.mbIgnorePath = true;

                    oPageXml = newWeb.GetPageXML();
                    XmlNodeList oNodelist;

                    if (!string.IsNullOrEmpty(xPath))
                    {
                        oNodelist = oPageXml.SelectNodes(xPath);
                        var oReturnXml = new XmlDocument();
                        var oReturnElmt = oReturnXml.CreateElement("Page");
                        oReturnXml.AppendChild(oReturnElmt);
                        foreach (XmlNode oNode in oNodelist)
                            // oReturnElmt.AppendChild(oNode.CloneNode(True))
                            AddExistingNode(ref oReturnElmt, oNode);
                        return oReturnXml;
                    }
                    else
                    {
                        return oPageXml;
                    }
                    newWeb = default;
                    return oNodelist;

                }

                catch (Exception ex)
                {
                    SelectElmt.InnerXml = "<item><label>GetPageXml Error - " + ex.Message + "</label><value>error</value></item>";

                    return SelectElmt;

                }

            }

            public object GetContentDetailXml(string ArtId)
            {
                // Dim SelectDoc As New XmlDocument()
                XmlElement SelectElmt = myWeb.moPageXml.CreateElement("select1");
                var oReturnXml = new XmlDocument();
                var oReturnElmt = oReturnXml.CreateElement("Page");
                oReturnXml.AppendChild(oReturnElmt);
                try
                {

                    // myWeb.GetContentDetailXml(Nothing, ArtId, True, False)

                    Tools.Xml.AddExistingNode(ref oReturnElmt, myWeb.BuildPageContentDetailXml(default, Convert.ToInt64(ArtId), true, false));

                    return oReturnXml;
                }


                catch (Exception ex)
                {
                    oReturnXml.DocumentElement.InnerXml = "<item><label>GetContentDetailXml Error - " + ex.Message + "</label><value>error</value></item>";
                    return oReturnXml;

                }

            }

            public object GetContentBriefXml(string ArtId)
            {
                // Dim SelectDoc As New XmlDocument()
                XmlElement SelectElmt = myWeb.moPageXml.CreateElement("select1");
                var oReturnXml = new XmlDocument();
                var oReturnElmt = oReturnXml.CreateElement("Page");
                oReturnXml.AppendChild(oReturnElmt);
                try
                {

                    // myWeb.GetContentDetailXml(Nothing, ArtId, True, False)

                    Tools.Xml.AddExistingNode(ref oReturnElmt, myWeb.GetContentBriefXml(default, Convert.ToInt64(ArtId)));

                    return oReturnXml;
                }


                catch (Exception ex)
                {
                    oReturnXml.DocumentElement.InnerXml = "<item><label>GetContentDetailXml Error - " + ex.Message + "</label><value>error</value></item>";
                    return oReturnXml;

                }

            }


            // Public Function SplitToNodeset(ByVal SourceNode As Object, ByVal delimiter As String) As Object

            // Dim oReturnXml As XmlDocument = New XmlDocument
            // Dim SourceSplit As String()
            // Dim i As Integer
            // Dim oContentPage As XmlElement
            // Try
            // oReturnXml.LoadXml(SourceNode)

            // SourceSplit = Split(oReturnXml.InnerXml, delimiter)

            // oReturnXml.InnerXml = ""
            // For i = 0 To SourceSplit.Length
            // oContentPage = oReturnXml.CreateElement("ContentPage")
            // oContentPage.SetAttribute("pageNo", i)
            // oContentPage.InnerXml = SourceSplit(i)
            // oReturnXml.AppendChild(oContentPage)
            // Next

            // Return oReturnXml

            // Catch ex As Exception
            // oReturnXml.DocumentElement.InnerXml = "<item><label>GetContentDetailXml Error - " & ex.Message & "</label><value>error</value></item>"
            // Return oReturnXml

            // End Try

            // End Function

            public object BundleJS(string CommaSeparatedFilenames, string TargetPath)
            {
                string sReturnString;
                try
                {
                    object AppVariableName = "js" + TargetPath.Replace("~", "").ToLowerInvariant();

                    bool bReset = false;
                    if (myWeb is null | gbDebug)
                    {
                        // likely to be in error condition
                        sReturnString = CommaSeparatedFilenames.Replace("~", "");
                    }
                    else
                    {
                        // Cache ProjectPath to avoid 10+ config lookups (saves ~200ms on bundle operations)
                        string projectPath = ProjectPath;

                        // Dim fsh As New Protean.fsHelper(myWeb.moCtx)
                        if (myWeb.moRequest["rebundle"] != null)
                        {
                            // 'code for deleting script.js file from the bundle folders.


                            if (myWeb.mbAdminMode)
                            {
                                bReset = true;
                            }
                        }
                        bool bAppVarExists = false;
                        if (myWeb.goApp.Get(AppVariableName.ToString()) != null)
                        {
                            bAppVarExists = true;
                        }

                        if (bAppVarExists == false)
                        {
                            // Use FileInfo pattern to reduce file system calls
                            string scriptPath = "/" + projectPath + "js" + TargetPath.Replace("~", "") + "/script.js";
                            var scriptFileInfo = new FileInfo(goServer.MapPath(scriptPath));
                            if (scriptFileInfo.Exists)
                            {
                                // regenerate the application variable from the files in the folder
                                // we do not want to recreate all js everytime the application pool is reset anymore.
                                myWeb.goApp.Set(AppVariableName.ToString(), scriptPath);
                                bAppVarExists = true;
                            }
                        }

                        if (myWeb.goApp.Get(AppVariableName.ToString()) != null & bReset == false)
                        {
                            sReturnString = Convert.ToString(myWeb.goApp.Get(AppVariableName.ToString()));
                        }
                        else
                        {
                            string appPath = myWeb.moRequest.ApplicationPath;
                            if (appPath.EndsWith("ewcommon") || appPath.EndsWith("ptn"))
                            {
                                CommaSeparatedFilenames = CommaSeparatedFilenames.Replace("~/", "~/../");
                            }
                          
                            CommaSeparatedFilenames = CommaSeparatedFilenames.TrimEnd(',');

                            string[] bundleFilePaths = CommaSeparatedFilenames.Split(',');
                            // we build the file
                            var nullBuilder = new NullBuilder();
                            var scriptTransformer = new ScriptTransformer();
                            var nullOrderer = new NullOrderer();
                            var Bundles = new System.Web.Optimization.BundleCollection();
                            string url;
                            string fileNameToSave = "";
                            string cmd = string.Empty;
                            int cntFile = 0;


                            var loopTo = bundleFilePaths.Length - 1;
                            for (cntFile = 0; cntFile <= loopTo; cntFile++)
                            {
                                url = Convert.ToString(bundleFilePaths[cntFile]);
                                if (!string.IsNullOrEmpty(url) & url.Contains("https"))
                                {
                                    fileNameToSave = url.Substring(url.LastIndexOf("/") + 1);
                                    if (!fileNameToSave.Contains(".js"))
                                    {
                                        fileNameToSave = fileNameToSave + ".js";
                                    }
                                    if (!Directory.Exists(goServer.MapPath("~/" + projectPath + "js/external/")))
                                    {
                                        Directory.CreateDirectory(goServer.MapPath("~/" + projectPath + "js/external/"));
                                    }
                                    if (!File.Exists(goServer.MapPath("~/" + projectPath + "js/external/") + fileNameToSave))
                                    {

                                        using (var wc = new System.Net.WebClient())
                                        {
                                            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
                                            wc.DownloadFile(url, goServer.MapPath("~/" + projectPath + "js/external/") + fileNameToSave);
                                        }
                                    }
                                    bundleFilePaths[cntFile] = "~/" + projectPath + ("js/external/" + fileNameToSave);
                                }
                            }

                            HttpContextWrapper CtxBase = new HttpContextWrapper(myWeb.moCtx);
                            BundleContext BundlesCtx = new System.Web.Optimization.BundleContext(CtxBase, Bundles, "~/" + projectPath + "js//");
                            BundlesCtx.EnableInstrumentation = false;

                            CustomScriptBundle jsBundle = new BundleTransformer.Core.Bundles.CustomScriptBundle(TargetPath);
                            jsBundle.Include(bundleFilePaths);
                            jsBundle.Builder = nullBuilder;
                            jsBundle.Transforms.Add(scriptTransformer);
                            jsBundle.Orderer = nullOrderer;

                            BundleTable.EnableOptimizations = true;

                            Bundles.Add(jsBundle);

                            // Dim instance As New CustomBundleResolver(Bundles, CtxBase)

                            string scriptFile;
                            scriptFile = TargetPath + "/script.js";

                            var fsh = new fsHelper(myWeb.moCtx);
                            fsh.initialiseVariables(fsHelper.LibraryType.Scripts);

                            BundleResponse br = Bundles.GetBundleFor(TargetPath).GenerateBundleResponse(BundlesCtx);
                            byte[] info = new System.Text.UTF8Encoding(true).GetBytes(br.Content);

                            string strFileName = "script.js";

                            if (info.Length < 10)
                            {
                                sReturnString = CommaSeparatedFilenames.Replace("~", "");

                                //string emptyerror = "This file is empty: " + bundleFilePaths.ToString();
                                //info = new System.Text.UTF8Encoding(true).GetBytes(emptyerror);
                                //strFileName = "empty.js";
                                //scriptFile = fsh.SaveFile(ref strFileName, TargetPath, info);//
                                //myWeb.moCtx.Application.Set(AppVariableName.ToString(), null);

                            }
                            else
                            {
                                scriptFile = fsh.SaveFile(ref strFileName, TargetPath, info);
                            }
                            if (scriptFile.StartsWith("ERROR: "))
                            {
                                myWeb.bPageCache = false;
                            }

                            if (scriptFile.StartsWith(TargetPath.TrimStart('~')))
                            {
                                // file has been saved successfully.
                                scriptFile = "/" + projectPath + "js" + scriptFile;
                                // Use FileInfo pattern to reduce file system calls
                                var savedFileInfo = new FileInfo(goServer.MapPath(scriptFile));
                                if (savedFileInfo.Exists)
                                {
                                    myWeb.goApp.Set(AppVariableName.ToString(), scriptFile);
                                }
                            }
                            else
                            {
                                // we have a file save error we should try again next request.
                                myWeb.bPageCache = false;
                            }

                            sReturnString = scriptFile;

                            info = null;
                            fsh = default;
                            BundlesCtx = null;
                            jsBundle = null;
                            Bundles = null;
                            nullBuilder = null;
                            scriptTransformer = null;
                            bundleFilePaths = null;

                        }
                    }
                    return sReturnString;
                    //sReturnString = null;
                }

                catch (IOException ex)    // New changes on 9/12/21'
                {
                    myWeb.bPageCache = false;
                    sReturnString = TargetPath + "/script.js?error=" + ex.Message;
                    // Return ioex.StackTrace
                    return sReturnString;
                }

                catch (Exception ex)
                {
                    myWeb.bPageCache = false;
                    return ex.Message;
                }

            }



            public object BundleCSS(string CommaSeparatedFilenames, string TargetPath)
            {
                if (CommaSeparatedFilenames.Split(',').Count() > 1)
                {
                    throw new NotSupportedException("BundleCSS: this function does not currently support multiple less files");
                }

                string sReturnString = "";
                string sReturnError = "";
                bool bReset = false;
                // Use cached ProjectPath property to avoid repeated config lookups
                string cProjectPath = myWeb != null ? ProjectPath : string.Empty;
                string AppVariableName = "css" + TargetPath.Replace("~", "").ToLowerInvariant();
                do
                {
                    try
                    {
                        // Throw New System.Exception("An exception has occurred.")

                        if (myWeb is null)
                        {
                            // ONLY HAPPENS ON ERROR PAGES
                            gbDebug = true;
                        }
                        else if (myWeb.moRequest != null)
                        {
                            if (myWeb.moRequest["reBundle"] != null)
                            {
                                bReset = true;
                            }
                        }

                        if (gbDebug)
                        {
                            // in debug mode we simply return the files as a list, for XSLT to render.
                            sReturnString = CommaSeparatedFilenames.Replace("~", "");
                        }
                        else
                        {

                            bool bAppVarExists = false;
                            // New logic to stop rebuilding css when application is killed or restarted.
                            if (myWeb.goApp.Get(AppVariableName) != null)
                            {
                                bAppVarExists = true;
                            }

                            if (bAppVarExists == false)
                            {
                                // Use FileInfo pattern to reduce file system calls
                                string stylePath = "/" + cProjectPath + "css" + TargetPath.Replace("~", "") + "/style.css";
                                var styleFileInfo = new FileInfo(goServer.MapPath(stylePath));
                                if (styleFileInfo.Exists)
                                {
                                    // regenerate the application variable from the files in the folder
                                    // we do not want to recreate all css everytime the application pool is reset anymore.
                                    string sReturnStringNew = "";
                                    foreach (var myFile in Directory.GetFiles(goServer.MapPath("/" + cProjectPath + "css" + TargetPath.Replace("~", "")), "*.css"))
                                        sReturnStringNew = sReturnStringNew + "/" + cProjectPath + "css" + TargetPath.Replace("~", "") + "/" + Path.GetFileName(myFile) + ",";
                                    myWeb.goApp.Set(AppVariableName, sReturnStringNew.Trim(','));
                                    bAppVarExists = true;
                                }
                            }


                            if (bAppVarExists & bReset == false)
                            {
                                // check to see if the filename is saved in the application variable.

                                sReturnString = Convert.ToString(myWeb.goApp.Get(AppVariableName));

                                if (!sReturnString.StartsWith("/" + cProjectPath + "css" + TargetPath.TrimStart('~')))
                                {
                                    myWeb.bPageCache = false;
                                }
                            }

                            else
                            {
                                Tools.Security.Impersonate oImp = null;
                                if (Convert.ToBoolean(myWeb.impersonationMode))
                                {
                                    oImp = new Tools.Security.Impersonate();
                                    if (oImp.ImpersonateValidUser(myWeb.moConfig["AdminAcct"], myWeb.moConfig["AdminDomain"], myWeb.moConfig["AdminPassword"], true, myWeb.moConfig["AdminGroup"]) == false)
                                    {
                                        sReturnString = "Admin-Account-Logon-Failure";
                                        return sReturnString;
                                    }
                                }

                                string appPath = myWeb.moRequest.ApplicationPath;
                                if (appPath.EndsWith("ewcommon") || appPath.EndsWith("ptn"))
                                {
                                    CommaSeparatedFilenames = CommaSeparatedFilenames.Replace("~/", "~/../");
                                }

                                // set the services urls list and call the handler request
                                var oCssWebClient = new CssWebClient(myWeb.moCtx, ref myWeb.msException) { ServiceUrlsList = CommaSeparatedFilenames.Split(',').ToList() };
                                oCssWebClient.SendCssHttpHandlerRequest();

                                string scriptFile = "";
                                var fsh = new fsHelper(myWeb.moCtx);

                                fsh.initialiseVariables(fsHelper.LibraryType.Style);

                                scriptFile = string.Format("{0}/style.css", TargetPath);
                                sReturnError = "error getting " + CommaSeparatedFilenames;
                                // sReturnError = "error getting " & oCssWebClient.FullCssFile

                                byte[] info = new System.Text.UTF8Encoding(true).GetBytes(oCssWebClient.FullCssFile);
                                // fsh.DeleteFile(goServer.MapPath("/" & myWeb.moConfig("ProjectPath") & "css" & scriptFile.TrimStart("~")))
                                // TS commented out as modified save file to overwrite by using WriteAllBytes
                                var cnt = default(int);
                                string maxAttempt = 5.ToString();
                                try
                                {
                                    var loopTo = Convert.ToInt16(maxAttempt);
                                    for (cnt = 1; cnt <= loopTo; cnt++)
                                    {
                                        string strStylecss = "style.css";
                                        scriptFile = fsh.SaveFile(ref strStylecss, TargetPath, info);
                                        if (!scriptFile.Contains("ERROR:"))
                                        {
                                            break;
                                        }
                                    }
                                }
                                catch (Exception)
                                {
                                    if (cnt < Convert.ToDouble(maxAttempt))
                                    {
                                        System.Threading.Thread.Sleep(500 * cnt);
                                    }
                                }

                                if (scriptFile.Contains("ERROR:"))
                                {
                                    myWeb.bPageCache = false;
                                    scriptFile = "/" + cProjectPath + "css" + string.Format("{0}/style.css", TargetPath);
                                }  // we can try adding addional error handling here if we have exact code returned from issue

                                if (scriptFile.StartsWith(TargetPath.TrimStart('~'), StringComparison.InvariantCultureIgnoreCase))
                                {
                                    sReturnString = "/" + cProjectPath + "css" + scriptFile;
                                }
                                else
                                {
                                    myWeb.bPageCache = false;
                                    sReturnString = "/" + cProjectPath + "css" + scriptFile;
                                }


                                // hdlrClient will store the resultant cssSplits, store them to disk and application state, and return the file list to the xslt transformation
                                for (int i = 0, loopTo1 = oCssWebClient.CssSplits.Count - 1; i <= loopTo1; i++)
                                {
                                    scriptFile = string.Format("{0}/style{1}.css", TargetPath, i);

                                    info = new System.Text.UTF8Encoding(true).GetBytes(oCssWebClient.CssSplits[i]);
                                    // fsh.DeleteFile(goServer.MapPath("/" & myWeb.moConfig("ProjectPath") & "css" & TargetFile.TrimStart("~") & "/" & String.Format("style{0}.css", i)))
                                    // TS commented out as modified save file to overwrite by using WriteAllBytes
                                    string strStyle = string.Format("style{0}.css", i);
                                    scriptFile = "/" + cProjectPath + "css" + fsh.SaveFile(ref strStyle, TargetPath, info);

                                    if (scriptFile.StartsWith("/" + cProjectPath + "css" + "ERROR: "))
                                    {
                                        myWeb.bPageCache = false;

                                    }

                                    if (scriptFile.StartsWith("/" + cProjectPath + "css" + TargetPath.TrimStart('~')))
                                    {
                                        // file has been saved successfully.
                                        sReturnString += "," + scriptFile;
                                    }
                                    else
                                    {
                                        // we have a file save error we should try again next request.
                                        sReturnError += scriptFile;
                                    }


                                }

                                if (sReturnString.StartsWith("/" + cProjectPath + "css"))
                                {
                                    // Use FileInfo pattern to reduce file system calls
                                    string finalStylePath = "/" + cProjectPath + "css" + TargetPath.Replace("~", "") + "/style.css";
                                    var finalStyleInfo = new FileInfo(goServer.MapPath(finalStylePath));
                                    if (finalStyleInfo.Exists)
                                    {
                                        myWeb.goApp.Set(AppVariableName, sReturnString);
                                    }
                                }
                                else
                                {
                                    sReturnString = sReturnString + sReturnError;
                                }

                                oCssWebClient = default;
                                fsh = default;

                                if ((bool)myWeb.impersonationMode)
                                {
                                    if (!(oImp == null))
                                    {
                                        oImp.UndoImpersonation();
                                        oImp = null;
                                    }
                                }
                            }
                        }
                        //sReturnString = null;
                        return sReturnString.Replace("~", "");
                    }
                    catch (IOException ioex)    // New changes on 9/12/21'
                    {
                        myWeb.bPageCache = false;
                        sReturnString = "/" + cProjectPath + string.Format("{0}/style.css", TargetPath) + "?ioException=" + ioex.Message;
                        // Return ioex.StackTrace
                        return sReturnString;
                    }
                    catch (Exception ex)
                    {
                        // OnComponentError(myWeb, New Protean.Tools.Errors.ErrorEventArgs("xslt.BundleCSS", "LayoutActions", ex, CommaSeparatedFilenames))
                        // My.Application.Log.WriteException(ex)

                        AddExceptionToEventLog(ex, sReturnString);

                        // regardless we should return the filename.
                        sReturnString = "/" + cProjectPath + "css" + string.Format("{0}/style.css", TargetPath);

                        myWeb.bPageCache = false; // This is not working 100% - can we understand why?????B

                        return sReturnString.Replace("~", "") + "?error=" + sReturnError + ex.Message + ex.StackTrace.Replace(",", "");
                    }
                }

                while (false);

            }


            public static string GetLatLong(string address)
            {
                // Static method - direct config lookup required (no caching available)
                System.Collections.Specialized.NameValueCollection moConfig = (System.Collections.Specialized.NameValueCollection)WebConfigurationManager.GetWebApplicationSection("protean/web");

                string apiKey = moConfig?["GoogleAPIKey"];
                if (string.IsNullOrEmpty(apiKey))
                {
                    return ",";
                }

                string url = $"https://maps.googleapis.com/maps/api/geocode/json?address={Uri.EscapeDataString(address)}&key={apiKey}";
                try
                {
                    using (HttpClient client = new HttpClient())
                    {
                        var response = client.GetAsync(url).Result;
                        var json = response.Content.ReadAsStringAsync().Result;
                        JObject obj = JObject.Parse(json);
                        var location = obj["results"]?[0]?["geometry"]?["location"];
                        if (location != null)
                        {
                            string lat = location["lat"].ToString();
                            string lng = location["lng"].ToString();
                            return $"{lat},{lng}";
                        }
                    }
                    return ",";
                }
                catch (Exception ex)
                {
                    return ",";
                }
            }
        }


        #endregion

    }


}