using AMP.GameInteraction.Components;
using AMP.Logging;
using AMP.Network.Packets.Implementation;
using AMP.SupportFunctions;
using Oculus.Platform.Models;
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using AMP.Web;

namespace AMP.Debugging {
	public static class LogUploader {
		public static IEnumerator UploadPlayerLog(bool uploadPreviousLog = false) {
			if(ModManager.safeFile == null) {
				Log.Err("Cannot upload player log: AMP settings are not initialized.");
				ShowResult("Log upload failed: AMP settings are not initialized.");
				yield break;
			}

			string logPath = GetLogPath(uploadPreviousLog);
			if(logPath == null) {
				Log.Err($"Cannot upload player log: {(uploadPreviousLog ? "previous" : "current")} log file was not found.");
				ShowResult($"Log upload failed: {(uploadPreviousLog ? "Previous" : "Current")} player log was not found.");
				yield break;
			}

			byte[] logData;
			try {
				logData = ReadLogFile(logPath);
			} catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) {
				Log.Err($"Failed to read player log at {logPath}: {e.Message}");
				ShowResult($"Log upload failed while reading the log:\n{e.Message}");
				yield break;
			}

			if(!MasterServer.Available) {
				ShowResult("Log upload failed:\n" + MasterServer.UNAVAILABLE_MESSAGE);
				yield break;
			}
			string username = Uri.EscapeDataString(UserData.CleanUsername(ModManager.safeFile.username) ?? "");
			string path = $"upload/playerlog.php?username={username}";
			WWWForm form = new WWWForm();
			form.AddBinaryData("file", logData, Path.GetFileName(logPath), "text/plain");

			Log.Debug($"Uploading {(uploadPreviousLog ? "previous" : "current")} player log to {MasterServer.Host}/{path}...");
			using(UnityWebRequest request = MasterServer.Post(path, form)) {
				yield return request.SendWebRequest();
				if(request.result == UnityWebRequest.Result.Success) {
					Log.Info($"Uploaded {(uploadPreviousLog ? "previous" : "current")} player log.");
					string result = request.downloadHandler.text;
					ShowResult(string.IsNullOrWhiteSpace(result) ? "Player log uploaded successfully." : result);
				} else {
					Log.Err($"Failed to upload player log: {request.error}");
					string result = request.downloadHandler == null ? "" : request.downloadHandler.text;
					ShowResult($"Player log upload failed: {request.error}\n{result}".Trim());
				}
			}
		}

		private static void ShowResult(string result) {
			PaperUI.Show(new PaperUIPacket("amp-log-upload-result", result, new string[] { "OK" }, new string[] { "OK" }));
		}

		private static byte[] ReadLogFile(string path) {
			using(FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
			using(MemoryStream buffer = new MemoryStream()) {
				stream.CopyTo(buffer);
				return buffer.ToArray();
			}
		}

		private static string GetLogPath(bool previousLog) {
			string currentLogPath = Application.consoleLogPath;
			string logDirectory = string.IsNullOrEmpty(currentLogPath)
				? Application.persistentDataPath
				: Path.GetDirectoryName(currentLogPath);

			if(!previousLog && !string.IsNullOrEmpty(currentLogPath) && File.Exists(currentLogPath)) {
				return currentLogPath;
			}

			string[] fileNames = previousLog
				? new[] { "Player-prev.log", "player.prev.log", "player-prev.log", "Player.prev.log" }
				: new[] { "Player.log", "player.log" };

			foreach(string fileName in fileNames) {
				string path = Path.Combine(logDirectory, fileName);
				if(File.Exists(path)) return path;
			}

			return null;
		}
	}
}
