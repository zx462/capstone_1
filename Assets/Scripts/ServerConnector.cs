using UnityEngine;
using UnityEngine.Networking;
using System.Collections;
using System;
using System.Collections.Generic;
using System.Text; // ★ JSON 전송을 위해 인코딩 기능 추가

// ---------------------------------------------------------
// [1] 데이터 클래스 정의
// ---------------------------------------------------------

// 1-1. 분석 결과 수신용 (/analyze 응답)
[System.Serializable]
public class ServerResponse
{
    public string status;
    public string image_url; // 서버가 저장한 이미지 경로
    public ResponseData data;
}
[System.Serializable]
public class UpdateRequest
{
    public string user_name;
    public string description; // 수정할 내용
    // 필요하면 object_label 등 다른 필드도 넣을 수 있음 (이번엔 설명만 수정하므로 생략 가능)
}

[System.Serializable]
public class ResponseData
{
    public List<RecognitionItem> recognition;
    public LocalizationData localization; // ★ 앵커 좌표 정보 추가
}

// ★ [신규] Localization 데이터 클래스
[System.Serializable]
public class LocalizationData
{
    public string anchor_id;
    public PoseData pose; // 앵커 좌표 (x, y, z)
    public RotationData rotation;
    public string prefix; // 방 번호 prefix
}

[System.Serializable]
public class PoseData
{
    public float x;
    public float y;
    public float z;
}

[System.Serializable]
public class RotationData
{
    public float x;
    public float y;
    public float z;
}

[System.Serializable]
public class RecognitionItem
{
    public string label;
    public float confidence;
    public List<string> colors;
}

// 1-2. ★ [신규] 등록 요청용 (/register 요청)
[System.Serializable]
public class RegisterRequest
{
    public string user_name;
    public string image_url;     // 분석 단계에서 받은 URL을 그대로 보냄
    public string object_label;  // 사용자가 수정한 이름
    public List<string> object_colors;
    public float anchor_x;
    public float anchor_y;
    public float anchor_z;
    public string visibility;
    // ★ [추가] 상세 설명을 담을 변수 추가!
    public string description;
    // ★ [추가] 방 번호 prefix
    public string prefix;
}
// [신규] 서버에서 받아올 물건 1개의 정보
[System.Serializable]
public class ObjectItem
{
    public int id;                // 아이디
    public string user_name;      // 유저 이름
    public string image_path;     // 이미지 경로
    public string object_label;   // 물건 이름
    public string created_at;     // 생성 날짜

    // ★ [추가됨] 색상과 설명
    public List<string> object_colors;
    public string description;

    // 위치 정보 (나중에 쓸 수 있음)
    public float anchor_x;
    public float anchor_y;
    public float anchor_z;

    // ★ [추가] visibility 필드 (visible, hidden, deleted)
    public string visibility;

    // ★ [추가] 위치 이름 (prefix)
    public string prefix;
}

[System.Serializable]
public class ObjectListResponse
{
    // ★ [수정] "items" -> "data" (서버가 "data": [...] 로 보내줌)
    public List<ObjectItem> data; 
}

// ---------------------------------------------------------
// [2] 서버 통신 메인 클래스
// ---------------------------------------------------------
public class ServerConnector : MonoBehaviour
{
    // 기본 주소 (본인 서버 IP 확인 필수)
    private string baseUrl = "https://fusiform-immemorially-randell.ngrok-free.dev"; 
    
    // ★ [고정값] user_name 설정 (모든 API 요청에 사용)
    private const string FIXED_USER_NAME = "User_1";

    // ★ [추가] 현재 유저 이름을 외부에서 접근할 수 있도록
    public static string CurrentUserName => FIXED_USER_NAME;
    
    // 경로 설정
    private string analyzePath = "/analyze";
    private string registerPath = "/register"; // ★ 등록 경로 추가
    private string objectsPath = "/objects"; // [추가] 목록 조회 경로


    // =================================================================================
    // 기능 1: 사진 분석 요청 (이미지 -> 이름, 색상, 사진, URL 반환)
    // =================================================================================
    // ★ 콜백 변경됨: Action<성공여부, 이름, 색상, 다운로드된_이미지, 이미지URL_문자열, 앵커X, 앵커Y, 앵커Z, prefix>
    // ★ touchX, touchY 파라미터 추가 (십자가 위치의 픽셀 좌표)
    public IEnumerator SendImage(Texture2D localPhoto, float touchX, float touchY, System.Action<bool, string, string, Texture2D, string, float, float, float, string> onComplete)
    {
        byte[] imageBytes = localPhoto.EncodeToJPG();
        WWWForm form = new WWWForm();
        form.AddBinaryData("file", imageBytes, "lost_item.jpg", "image/jpeg");

        // ★ 십자가 위치 - SAHI용 픽셀 좌표로 전송
        form.AddField("touch_x", touchX.ToString("F1"));
        form.AddField("touch_y", touchY.ToString("F1"));
        Debug.Log($"[ServerConnector] 터치 좌표 전송: ({touchX}, {touchY}) / 이미지 크기: {localPhoto.width}x{localPhoto.height}");

        string fullAnalyzeUrl = baseUrl + analyzePath;
        Debug.Log("서버 분석 요청: " + fullAnalyzeUrl);

        using (UnityWebRequest www = UnityWebRequest.Post(fullAnalyzeUrl, form))
        {
            // ★ ngrok 무료 플랜 403 에러 방지를 위한 헤더 추가
            www.SetRequestHeader("ngrok-skip-browser-warning", "true");
            
            yield return www.SendWebRequest();

            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError("통신 에러: " + www.error);
                // ★ 실패 시 false 전달
                // 콜백 시그니처: (bool, string, string, Texture2D, string, float, float, float, string)
                onComplete(false, "통신 에러", "확인불가", null, "", 0f, 0f, 0f, ""); 
                yield break;
            }

            Debug.Log("서버 응답: " + www.downloadHandler.text);

            ServerResponse response = null;
            string detectedName = "";
            string detectedColor = "";
            string serverImageUrl = "";
            float anchorX = 0f;
            float anchorY = 0f;
            float anchorZ = 0f;
            string prefix = null;
            bool isSuccess = false; // 기본은 실패로 가정

            try
            {
                response = JsonUtility.FromJson<ServerResponse>(www.downloadHandler.text);

                // ★ [핵심] 서버가 준 status가 "success"인지 확인!
                if (response != null && response.status == "success")
                {
                    isSuccess = true; // 성공!

                    if (response.data != null && response.data.recognition.Count > 0)
                    {
                        RecognitionItem item = response.data.recognition[0];
                        detectedName = item.label;
                        detectedColor = (item.colors != null && item.colors.Count > 0) ? item.colors[0] : "Unknown";
                    }
                    serverImageUrl = response.image_url;
                    
                    // ★ [추가] Localization 데이터에서 앵커 좌표 추출
                    if (response.data != null && response.data.localization != null)
                    {
                        LocalizationData loc = response.data.localization;
                        if (loc.pose != null)
                        {
                            anchorX = loc.pose.x;
                            anchorY = loc.pose.y;
                            anchorZ = loc.pose.z;
                            Debug.Log($"[ServerConnector] 앵커 좌표 수신: ({anchorX}, {anchorY}, {anchorZ})");
                        }
                        if (!string.IsNullOrEmpty(loc.prefix))
                        {
                            prefix = loc.prefix;
                            Debug.Log($"[ServerConnector] Prefix 수신: {prefix}");
                        }
                    }
                }
                else
                {
                    // status가 error거나 비어있음
                    Debug.LogWarning("AI 인식 실패 (Status가 success가 아님)");
                    isSuccess = false;
                }
            }
            catch (Exception e)
            {
                Debug.LogError("파싱 실패: " + e.Message);
                isSuccess = false;
            }

            // ... (이미지 다운로드 코드는 성공했을 때만 실행하도록 조건 추가 가능하지만, 
            // 일단 기존 흐름 유지하되 image_url이 있을 때만 다운로드 하게 되어있으므로 괜찮음) ...
            
            Texture2D finalImage = null;
            if (isSuccess && !string.IsNullOrEmpty(serverImageUrl))
            {
                // ... (이미지 다운로드 로직: 기존 코드와 동일) ...
                string fullImageUrl = baseUrl + serverImageUrl;
                using (UnityWebRequest imageRequest = UnityWebRequestTexture.GetTexture(fullImageUrl))
                {
                    yield return imageRequest.SendWebRequest();
                    if (imageRequest.result == UnityWebRequest.Result.Success)
                        finalImage = DownloadHandlerTexture.GetContent(imageRequest);
                }
            }

            // ★ 최종 결과 전달 (성공 여부, 앵커 좌표, prefix 포함)
            onComplete(isSuccess, detectedName, detectedColor, finalImage, serverImageUrl, anchorX, anchorY, anchorZ, prefix ?? "");
        }
    }


    // =================================================================================
    // 기능 2: ★ [신규] 최종 등록 요청 (JSON -> DB 저장)
    // =================================================================================
    // ★ [수정] 앵커 좌표와 prefix를 파라미터로 받도록 변경
    public IEnumerator RegisterItem(RegisterRequest data, float anchorX, float anchorY, float anchorZ, string prefix, System.Action<bool> onComplete)
    {
        string url = baseUrl + registerPath;

        // ★ user_name을 고정값으로 설정
        data.user_name = FIXED_USER_NAME;
        
        // ★ [추가] 앵커 좌표와 prefix 설정
        data.anchor_x = anchorX;
        data.anchor_y = anchorY;
        data.anchor_z = anchorZ;
        if (!string.IsNullOrEmpty(prefix))
        {
            data.prefix = prefix;
        }
        
        Debug.Log($"[ServerConnector] 등록 요청 - 앵커 좌표: ({anchorX}, {anchorY}, {anchorZ}), prefix: {prefix}");

        // 1. 데이터를 JSON 문자열로 변환
        string jsonBody = JsonUtility.ToJson(data);
        
        // 2. 바이트 배열로 변환 (한글 깨짐 방지 UTF8)
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);

        // 3. POST 요청 설정 (application/json)
        using (UnityWebRequest request = new UnityWebRequest(url, "POST"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            // ★ ngrok 무료 플랜 403 에러 방지를 위한 헤더 추가
            request.SetRequestHeader("ngrok-skip-browser-warning", "true");

            Debug.Log($"등록 요청 전송: {jsonBody}");

            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
            {
                Debug.Log("등록 성공: " + request.downloadHandler.text);
                onComplete(true);
            }
            else
            {
                Debug.LogError("등록 실패: " + request.error);
                onComplete(false);
            }
        }
    }
    // =================================================================================
    // 기능 3: ★ [신규] 물건 목록 가져오기 (GET)
    // =================================================================================
    public IEnumerator GetObjectList(System.Action<List<ObjectItem>> onComplete)
    {
        string url = baseUrl + objectsPath + "?skip=0&limit=100";

        using (UnityWebRequest www = UnityWebRequest.Get(url))
        {
            // ★ ngrok 무료 플랜 403 에러 방지를 위한 헤더 추가
            www.SetRequestHeader("ngrok-skip-browser-warning", "true");
            
            Debug.Log("목록 조회 요청: " + url);
            yield return www.SendWebRequest();

            if (www.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError("목록 조회 실패: " + www.error);
                onComplete(null);
            }
            else
            {
                // Debug.Log("목록 응답: " + www.downloadHandler.text);

                try
                {
                    // JSON 파싱
                    ObjectListResponse response = JsonUtility.FromJson<ObjectListResponse>(www.downloadHandler.text);
                    
                    // ★ [수정] response.items 가 아니라 response.data 입니다!
                    if (response != null && response.data != null)
                    {
                        onComplete(response.data); // data를 넘겨줌
                       // print("가져오는 data 정보 : " + response.data.Count);
                    }
                    else
                    {
                        Debug.LogWarning("데이터가 없습니다.");
                        onComplete(new List<ObjectItem>());
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError("파싱 에러: " + e.Message);
                    onComplete(null);
                }
            }
        }
    }

    // =================================================================================
    // 기능 4: ★ [신규] 분실물 visibility 업데이트 (회수 처리)
    // =================================================================================
    public IEnumerator UpdateVisibility(int objectId, string visibility, System.Action<bool> onComplete)
    {
        string url = baseUrl + objectsPath + "/" + objectId + "/visibility";

        // ★ user_name을 고정값으로 사용
        string jsonBody = $"{{\"user_name\": \"{FIXED_USER_NAME}\", \"visibility\": \"{visibility}\"}}";
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);

        // PATCH 요청
        using (UnityWebRequest request = new UnityWebRequest(url, "PATCH"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            // ★ ngrok 무료 플랜 403 에러 방지를 위한 헤더 추가
            request.SetRequestHeader("ngrok-skip-browser-warning", "true");

            Debug.Log($"[ServerConnector] Visibility 업데이트 요청: {url}, body: {jsonBody}");

            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
            {
                Debug.Log($"[ServerConnector] Visibility 업데이트 성공: {request.downloadHandler.text}");
                onComplete(true);
            }
            else
            {
                Debug.LogError($"[ServerConnector] Visibility 업데이트 실패: {request.error}");
                onComplete(false);
            }
        }
    }
    // =================================================================================
    // 기능 5: ★ [신규] 물건 정보 수정 (PATCH) - 설명만 수정
    // =================================================================================
    public IEnumerator UpdateObject(int objectId, string newDescription, System.Action<bool> onComplete)
    {
        string url = $"{baseUrl}{objectsPath}/{objectId}"; // 예: .../objects/15

        // Body 데이터 생성
        UpdateRequest req = new UpdateRequest();
        req.user_name = FIXED_USER_NAME; // ★ 고정값 사용
        req.description = newDescription;

        string jsonBody = JsonUtility.ToJson(req);
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);

        // PUT 요청
        using (UnityWebRequest request = new UnityWebRequest(url, "PUT"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            // ★ ngrok 무료 플랜 403 에러 방지를 위한 헤더 추가
            request.SetRequestHeader("ngrok-skip-browser-warning", "true");

            Debug.Log($"수정 요청 (PUT): {url} -> {newDescription}");
            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
            {
                Debug.Log($"수정 성공: {request.downloadHandler.text}");
                onComplete(true);
            }
            else
            {
                Debug.LogError($"수정 실패: {request.error} / {request.downloadHandler.text}");
                onComplete(false);
            }
        }
    }
    
    // =================================================================================
    // 기능 6: ★ [신규] 물건 삭제 (DELETE)
    // =================================================================================
    public IEnumerator DeleteObject(int objectId, System.Action<bool> onComplete)
    {
        string url = $"{baseUrl}{objectsPath}/{objectId}";

        // Swagger를 보니 DELETE에도 Body(user_name)가 필요함
        UpdateRequest req = new UpdateRequest();
        req.user_name = FIXED_USER_NAME; // ★ 고정값 사용 
        
        string jsonBody = JsonUtility.ToJson(req);
        byte[] bodyRaw = Encoding.UTF8.GetBytes(jsonBody);

        // DELETE 요청 만들기 (Body 포함)
        using (UnityWebRequest request = new UnityWebRequest(url, "DELETE"))
        {
            request.uploadHandler = new UploadHandlerRaw(bodyRaw);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            // ★ ngrok 무료 플랜 403 에러 방지를 위한 헤더 추가
            request.SetRequestHeader("ngrok-skip-browser-warning", "true");

            Debug.Log($"삭제 요청: {url}");
            yield return request.SendWebRequest();

            if (request.result == UnityWebRequest.Result.Success)
            {
                Debug.Log("삭제 성공");
                onComplete(true);
            }
            else
            {
                Debug.LogError($"삭제 실패: {request.error}");
                onComplete(false);
            }
        }
    }

}